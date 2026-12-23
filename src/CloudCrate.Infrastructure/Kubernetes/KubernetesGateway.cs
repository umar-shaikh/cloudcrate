using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Kubernetes;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Enums;
using k8s;
using k8s.Autorest;
using k8s.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Kubernetes;

public sealed partial class KubernetesGateway(
    IOptions<KubernetesOptions> options,
    ILogger<KubernetesGateway> logger) : IKubernetesGateway, IDisposable
{
    private const int MaxLogCharacters = 65_536;
    private const int EventLimit = 100;

    private readonly KubernetesOptions _options = options.Value;
    private readonly object _clientLock = new();
    private k8s.Kubernetes? _client;

    public void Dispose()
    {
        lock (_clientLock)
        {
            _client?.Dispose();
            _client = null;
        }

        GC.SuppressFinalize(this);
    }

    public async Task<KubernetesHealth> CheckHealthAsync(CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured)
        {
            return new KubernetesHealth(false, false, null, "Kubernetes integration is not configured.");
        }

        var client = TryGetClient(out var configurationError);
        if (client is null)
        {
            return new KubernetesHealth(true, false, null, configurationError ?? "Kubernetes client could not be configured.");
        }

        var stopwatch = Stopwatch.StartNew();
        using var timeout = CreateTimeoutSource(cancellationToken);
        try
        {
            await client.Version.GetCodeAsync(timeout.Token);
            stopwatch.Stop();
            return new KubernetesHealth(true, true, stopwatch.ElapsedMilliseconds, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new KubernetesHealth(true, false, stopwatch.ElapsedMilliseconds, "Kubernetes API request timed out.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            stopwatch.Stop();
            LogHealthCheckFailed(logger, exception);
            return new KubernetesHealth(true, false, stopwatch.ElapsedMilliseconds, "Kubernetes API is unavailable.");
        }
    }

    public async Task ApplyEnvironmentAsync(EnvironmentDesiredSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var client = GetClient();
        using var timeout = CreateTimeoutSource(cancellationToken);
        var token = timeout.Token;

        try
        {
            await EnsureNamespaceAsync(client, spec, token);
            await EnsureConfigMapAsync(client, spec, token);
            await EnsureLimitRangeAsync(client, spec, token);
            await EnsureResourceQuotaAsync(client, spec, token);
            await EnsureNetworkPolicyAsync(client, spec, token);
            await EnsureServiceAsync(client, spec, token);
            await EnsureDeploymentAsync(client, spec, token);
            await EnsureIngressAsync(client, spec, token);
        }
        catch (KubernetesGatewayException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new KubernetesGatewayException(
                $"Kubernetes request for namespace '{spec.Namespace}' timed out.",
                ErrorCategory.KubernetesApiUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogWriteFailed(logger, spec.Namespace, exception);
            throw new KubernetesGatewayException(
                $"Failed to apply Kubernetes resources for namespace '{spec.Namespace}'.",
                CategoryFor(exception, ErrorCategory.ProvisioningFailed),
                exception);
        }
    }

    public async Task DeleteEnvironmentAsync(
        Guid environmentId,
        string namespaceName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        var client = GetClient();
        using var timeout = CreateTimeoutSource(cancellationToken);
        var token = timeout.Token;

        try
        {
            V1Namespace existing;
            try
            {
                existing = await client.CoreV1.ReadNamespaceAsync(namespaceName, cancellationToken: token);
            }
            catch (HttpOperationException exception) when (IsNotFound(exception))
            {
                return;
            }

            EnsureOwnership(existing.Metadata?.Labels, environmentId, namespaceName);

            try
            {
                await client.CoreV1.DeleteNamespaceAsync(namespaceName, cancellationToken: token);
            }
            catch (HttpOperationException exception) when (IsNotFound(exception))
            {
            }
        }
        catch (KubernetesGatewayException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new KubernetesGatewayException(
                $"Kubernetes cleanup request for namespace '{namespaceName}' timed out.",
                ErrorCategory.KubernetesApiUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogWriteFailed(logger, namespaceName, exception);
            throw new KubernetesGatewayException(
                $"Failed to delete Kubernetes namespace '{namespaceName}'.",
                CategoryFor(exception, ErrorCategory.CleanupFailed),
                exception);
        }
    }

    public async Task RestartDeploymentAsync(
        Guid environmentId,
        string namespaceName,
        DateTimeOffset restartedAt,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        var client = GetClient();
        using var timeout = CreateTimeoutSource(cancellationToken);
        var token = timeout.Token;

        try
        {
            var deployment = await client.AppsV1.ReadNamespacedDeploymentAsync(
                KubernetesResourceFactory.DeploymentName,
                namespaceName,
                cancellationToken: token);
            EnsureOwnership(deployment.Metadata?.Labels, environmentId, namespaceName);
            deployment.Spec ??= new V1DeploymentSpec();
            deployment.Spec.Template ??= new V1PodTemplateSpec();
            deployment.Spec.Template.Metadata ??= new V1ObjectMeta();
            var annotations = new Dictionary<string, string>(
                deployment.Spec.Template.Metadata.Annotations ?? new Dictionary<string, string>(),
                StringComparer.Ordinal)
            {
                [KubernetesResourceFactory.RestartedAtAnnotation] = restartedAt
                    .ToUniversalTime()
                    .ToString("O", CultureInfo.InvariantCulture)
            };
            deployment.Spec.Template.Metadata.Annotations = annotations;

            await client.AppsV1.ReplaceNamespacedDeploymentAsync(
                deployment,
                KubernetesResourceFactory.DeploymentName,
                namespaceName,
                cancellationToken: token);
        }
        catch (KubernetesGatewayException)
        {
            throw;
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            throw new KubernetesGatewayException(
                $"Deployment for namespace '{namespaceName}' was not found.",
                ErrorCategory.ProvisioningFailed,
                exception);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new KubernetesGatewayException(
                $"Kubernetes restart request for namespace '{namespaceName}' timed out.",
                ErrorCategory.KubernetesApiUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogWriteFailed(logger, namespaceName, exception);
            throw new KubernetesGatewayException(
                $"Failed to restart the deployment for namespace '{namespaceName}'.",
                CategoryFor(exception, ErrorCategory.ProvisioningFailed),
                exception);
        }
    }

    public async Task<EnvironmentResourcesDto> GetResourcesAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var observedAt = DateTimeOffset.UtcNow;
        if (!_options.IsConfigured)
        {
            return EmptyResources(observedAt, "Kubernetes integration is not configured.");
        }

        var client = TryGetClient(out var configurationError);
        if (client is null)
        {
            return EmptyResources(observedAt, configurationError ?? "Kubernetes client could not be configured.");
        }

        using var timeout = CreateTimeoutSource(cancellationToken);
        var token = timeout.Token;
        try
        {
            string? namespacePhase;
            try
            {
                var namespaceResource = await client.CoreV1.ReadNamespaceAsync(target.Namespace, cancellationToken: token);
                namespacePhase = namespaceResource.Status?.Phase;
            }
            catch (HttpOperationException exception) when (IsNotFound(exception))
            {
                return new EnvironmentResourcesDto(
                    true,
                    "Environment namespace was not found.",
                    observedAt,
                    "Missing",
                    Array.Empty<DeploymentStatusDto>(),
                    Array.Empty<PodStatusDto>(),
                    Array.Empty<ServiceStatusDto>(),
                    Array.Empty<IngressStatusDto>());
            }

            var selector = BuildLabelSelector(target.EnvironmentId);
            var deploymentsTask = client.AppsV1.ListNamespacedDeploymentAsync(
                target.Namespace,
                labelSelector: selector,
                cancellationToken: token);
            var podsTask = client.CoreV1.ListNamespacedPodAsync(
                target.Namespace,
                labelSelector: selector,
                cancellationToken: token);
            var servicesTask = client.CoreV1.ListNamespacedServiceAsync(
                target.Namespace,
                labelSelector: selector,
                cancellationToken: token);
            var ingressesTask = client.NetworkingV1.ListNamespacedIngressAsync(
                target.Namespace,
                labelSelector: selector,
                cancellationToken: token);

            await Task.WhenAll(deploymentsTask, podsTask, servicesTask, ingressesTask);

            var deployments = (await deploymentsTask).Items
                .Select(deployment => new DeploymentStatusDto(
                    deployment.Metadata?.Name ?? "unknown",
                    deployment.Spec?.Replicas ?? 0,
                    deployment.Status?.ReadyReplicas ?? 0,
                    deployment.Status?.AvailableReplicas ?? 0,
                    deployment.Status?.UpdatedReplicas ?? 0,
                    deployment.Status?.ObservedGeneration ?? 0,
                    deployment.Metadata?.Generation ?? 0))
                .ToList();

            var pods = (await podsTask).Items
                .Select(pod => new PodStatusDto(
                    pod.Metadata?.Name ?? "unknown",
                    pod.Status?.Phase ?? "Unknown",
                    pod.Status?.Conditions?.Any(condition =>
                        string.Equals(condition.Type, "Ready", StringComparison.Ordinal) &&
                        string.Equals(condition.Status, "True", StringComparison.Ordinal)) ?? false,
                    pod.Status?.ContainerStatuses?.Sum(status => status.RestartCount) ?? 0,
                    ToDateTimeOffset(pod.Status?.StartTime),
                    pod.Spec?.NodeName,
                    pod.Spec?.Containers?.FirstOrDefault()?.Image))
                .ToList();

            var services = (await servicesTask).Items
                .Select(service => new ServiceStatusDto(
                    service.Metadata?.Name ?? "unknown",
                    service.Spec?.ClusterIP,
                    service.Spec?.Ports?.Select(port => port.Port).ToList() ?? []))
                .ToList();

            var ingresses = (await ingressesTask).Items
                .Select(ingress => new IngressStatusDto(
                    ingress.Metadata?.Name ?? "unknown",
                    ingress.Spec?.Rules?.FirstOrDefault()?.Host,
                    ingress.Status?.LoadBalancer?.Ingress?
                        .Select(entry => entry.Ip ?? entry.Hostname)
                        .Where(address => !string.IsNullOrWhiteSpace(address))
                        .Select(address => address!)
                        .ToList() ?? []))
                .ToList();

            return new EnvironmentResourcesDto(
                true,
                null,
                observedAt,
                namespacePhase,
                deployments,
                pods,
                services,
                ingresses);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return EmptyResources(observedAt, "Kubernetes API request timed out.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogReadFailed(logger, target.Namespace, exception);
            return EmptyResources(observedAt, "Kubernetes API is unavailable.");
        }
    }

    public async Task<EnvironmentEventsDto> GetEventsAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!_options.IsConfigured)
        {
            return new EnvironmentEventsDto(false, "Kubernetes integration is not configured.", []);
        }

        var client = TryGetClient(out var configurationError);
        if (client is null)
        {
            return new EnvironmentEventsDto(false, configurationError ?? "Kubernetes client could not be configured.", []);
        }

        using var timeout = CreateTimeoutSource(cancellationToken);
        var token = timeout.Token;
        try
        {
            var eventList = await client.CoreV1.ListNamespacedEventAsync(target.Namespace, cancellationToken: token);
            var events = eventList.Items
                .OrderByDescending(item => item.LastTimestamp ?? item.EventTime ?? item.Metadata?.CreationTimestamp ?? DateTime.MinValue)
                .Take(EventLimit)
                .Select(item => new EnvironmentEventDto(
                    ToDateTimeOffset(item.LastTimestamp ?? item.EventTime ?? item.Metadata?.CreationTimestamp),
                    item.Type ?? "Normal",
                    item.Reason ?? "Unknown",
                    item.Message ?? string.Empty,
                    item.InvolvedObject?.Kind,
                    item.InvolvedObject?.Name,
                    item.Count ?? 0))
                .ToList();

            return new EnvironmentEventsDto(true, null, events);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new EnvironmentEventsDto(false, "Kubernetes API request timed out.", []);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogReadFailed(logger, target.Namespace, exception);
            return new EnvironmentEventsDto(false, "Kubernetes API is unavailable.", []);
        }
    }

    public async Task<EnvironmentLogsDto> GetLogsAsync(
        EnvironmentKubernetesTarget target,
        string? podName,
        string? container,
        int? tailLines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!_options.IsConfigured)
        {
            return new EnvironmentLogsDto(false, "Kubernetes integration is not configured.", null, null, null, false);
        }

        var client = TryGetClient(out var configurationError);
        if (client is null)
        {
            return new EnvironmentLogsDto(
                false,
                configurationError ?? "Kubernetes client could not be configured.",
                null,
                null,
                null,
                false);
        }

        using var timeout = CreateTimeoutSource(cancellationToken);
        var token = timeout.Token;
        try
        {
            var podList = await client.CoreV1.ListNamespacedPodAsync(
                target.Namespace,
                labelSelector: BuildLabelSelector(target.EnvironmentId),
                cancellationToken: token);

            var pod = string.IsNullOrWhiteSpace(podName)
                ? podList.Items.FirstOrDefault(item =>
                      string.Equals(item.Status?.Phase, "Running", StringComparison.Ordinal)) ?? podList.Items.FirstOrDefault()
                : podList.Items.FirstOrDefault(item =>
                      string.Equals(item.Metadata?.Name, podName.Trim(), StringComparison.Ordinal));

            if (pod is null)
            {
                var error = string.IsNullOrWhiteSpace(podName)
                    ? "No pods were found for this environment."
                    : $"Pod '{podName.Trim()}' was not found.";
                return new EnvironmentLogsDto(true, error, podName, container, null, false);
            }

            var resolvedPodName = pod.Metadata?.Name;
            if (string.IsNullOrWhiteSpace(resolvedPodName))
            {
                return new EnvironmentLogsDto(true, "Pod name is unavailable.", null, container, null, false);
            }

            var resolvedContainer = string.IsNullOrWhiteSpace(container)
                ? pod.Spec?.Containers?.FirstOrDefault()?.Name
                : container.Trim();
            var lines = Math.Clamp(tailLines ?? 200, 1, Math.Max(1, _options.MaxLogLines));

            await using var stream = await client.CoreV1.ReadNamespacedPodLogAsync(
                resolvedPodName,
                target.Namespace,
                container: resolvedContainer,
                limitBytes: MaxLogCharacters,
                tailLines: lines,
                cancellationToken: token);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
            var logs = await reader.ReadToEndAsync(token);
            var truncated = logs.Length > MaxLogCharacters;
            if (truncated)
            {
                logs = logs[..MaxLogCharacters];
            }

            return new EnvironmentLogsDto(
                true,
                null,
                resolvedPodName,
                resolvedContainer,
                logs,
                truncated);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new EnvironmentLogsDto(false, "Kubernetes API request timed out.", null, null, null, false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogReadFailed(logger, target.Namespace, exception);
            return new EnvironmentLogsDto(false, "Kubernetes API is unavailable.", null, null, null, false);
        }
    }

    private async Task EnsureNamespaceAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateNamespace(spec);
        try
        {
            var existing = await client.CoreV1.ReadNamespaceAsync(spec.Namespace, cancellationToken: cancellationToken);
            EnsureOwnership(existing.Metadata?.Labels, spec.EnvironmentId, spec.Namespace);
            if (existing.Metadata is null)
            {
                existing.Metadata = new V1ObjectMeta { Name = spec.Namespace };
            }

            existing.Metadata.Labels = Merge(existing.Metadata.Labels, desired.Metadata?.Labels);
            existing.Metadata.Annotations = Merge(existing.Metadata.Annotations, desired.Metadata?.Annotations);
            await client.CoreV1.ReplaceNamespaceAsync(existing, spec.Namespace, cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.CoreV1.CreateNamespaceAsync(desired, cancellationToken: cancellationToken);
        }
    }

    private static async Task EnsureConfigMapAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateConfigMap(spec);
        try
        {
            var existing = await client.CoreV1.ReadNamespacedConfigMapAsync(
                KubernetesResourceFactory.ConfigMapName,
                spec.Namespace,
                cancellationToken: cancellationToken);
            desired.Metadata.ResourceVersion = existing.Metadata?.ResourceVersion;
            await client.CoreV1.ReplaceNamespacedConfigMapAsync(
                desired,
                KubernetesResourceFactory.ConfigMapName,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.CoreV1.CreateNamespacedConfigMapAsync(desired, spec.Namespace, cancellationToken: cancellationToken);
        }
    }

    private static async Task EnsureLimitRangeAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateLimitRange(spec);
        try
        {
            var existing = await client.CoreV1.ReadNamespacedLimitRangeAsync(
                KubernetesResourceFactory.LimitRangeName,
                spec.Namespace,
                cancellationToken: cancellationToken);
            desired.Metadata.ResourceVersion = existing.Metadata?.ResourceVersion;
            await client.CoreV1.ReplaceNamespacedLimitRangeAsync(
                desired,
                KubernetesResourceFactory.LimitRangeName,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.CoreV1.CreateNamespacedLimitRangeAsync(desired, spec.Namespace, cancellationToken: cancellationToken);
        }
    }

    private static async Task EnsureResourceQuotaAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateResourceQuota(spec);
        try
        {
            var existing = await client.CoreV1.ReadNamespacedResourceQuotaAsync(
                KubernetesResourceFactory.ResourceQuotaName,
                spec.Namespace,
                cancellationToken: cancellationToken);
            desired.Metadata.ResourceVersion = existing.Metadata?.ResourceVersion;
            await client.CoreV1.ReplaceNamespacedResourceQuotaAsync(
                desired,
                KubernetesResourceFactory.ResourceQuotaName,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.CoreV1.CreateNamespacedResourceQuotaAsync(desired, spec.Namespace, cancellationToken: cancellationToken);
        }
    }

    private static async Task EnsureNetworkPolicyAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateNetworkPolicy(spec);
        try
        {
            var existing = await client.NetworkingV1.ReadNamespacedNetworkPolicyAsync(
                KubernetesResourceFactory.NetworkPolicyName,
                spec.Namespace,
                cancellationToken: cancellationToken);
            desired.Metadata.ResourceVersion = existing.Metadata?.ResourceVersion;
            await client.NetworkingV1.ReplaceNamespacedNetworkPolicyAsync(
                desired,
                KubernetesResourceFactory.NetworkPolicyName,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.NetworkingV1.CreateNamespacedNetworkPolicyAsync(
                desired,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
    }

    private static async Task EnsureServiceAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateService(spec);
        try
        {
            var existing = await client.CoreV1.ReadNamespacedServiceAsync(
                KubernetesResourceFactory.ServiceName,
                spec.Namespace,
                cancellationToken: cancellationToken);
            desired.Metadata.ResourceVersion = existing.Metadata?.ResourceVersion;
            desired.Spec.ClusterIP = existing.Spec?.ClusterIP;
            desired.Spec.ClusterIPs = existing.Spec?.ClusterIPs;
            desired.Spec.IpFamilies = existing.Spec?.IpFamilies;
            desired.Spec.IpFamilyPolicy = existing.Spec?.IpFamilyPolicy;
            await client.CoreV1.ReplaceNamespacedServiceAsync(
                desired,
                KubernetesResourceFactory.ServiceName,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.CoreV1.CreateNamespacedServiceAsync(desired, spec.Namespace, cancellationToken: cancellationToken);
        }
    }

    private static async Task EnsureDeploymentAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateDeployment(spec);
        try
        {
            var existing = await client.AppsV1.ReadNamespacedDeploymentAsync(
                KubernetesResourceFactory.DeploymentName,
                spec.Namespace,
                cancellationToken: cancellationToken);
            desired.Metadata.ResourceVersion = existing.Metadata?.ResourceVersion;
            await client.AppsV1.ReplaceNamespacedDeploymentAsync(
                desired,
                KubernetesResourceFactory.DeploymentName,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.AppsV1.CreateNamespacedDeploymentAsync(desired, spec.Namespace, cancellationToken: cancellationToken);
        }
    }

    private static async Task EnsureIngressAsync(
        k8s.Kubernetes client,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var desired = KubernetesResourceFactory.CreateIngress(spec);
        try
        {
            var existing = await client.NetworkingV1.ReadNamespacedIngressAsync(
                KubernetesResourceFactory.IngressName,
                spec.Namespace,
                cancellationToken: cancellationToken);
            desired.Metadata.ResourceVersion = existing.Metadata?.ResourceVersion;
            await client.NetworkingV1.ReplaceNamespacedIngressAsync(
                desired,
                KubernetesResourceFactory.IngressName,
                spec.Namespace,
                cancellationToken: cancellationToken);
        }
        catch (HttpOperationException exception) when (IsNotFound(exception))
        {
            await client.NetworkingV1.CreateNamespacedIngressAsync(desired, spec.Namespace, cancellationToken: cancellationToken);
        }
    }

    private k8s.Kubernetes GetClient()
    {
        if (!_options.IsConfigured)
        {
            throw new KubernetesNotConfiguredException();
        }

        var client = TryGetClient(out var error);
        if (client is null)
        {
            throw new KubernetesGatewayException(
                error ?? "Kubernetes client could not be configured.",
                ErrorCategory.KubernetesApiUnavailable);
        }

        return client;
    }

    private k8s.Kubernetes? TryGetClient(out string? error)
    {
        if (!_options.IsConfigured)
        {
            error = "Kubernetes integration is not configured.";
            return null;
        }

        if (_client is not null)
        {
            error = null;
            return _client;
        }

        lock (_clientLock)
        {
            if (_client is not null)
            {
                error = null;
                return _client;
            }

            try
            {
                var configuration = _options.InCluster
                    ? KubernetesClientConfiguration.InClusterConfig()
                    : KubernetesClientConfiguration.BuildConfigFromConfigFile(
                        _options.KubeConfigPath,
                        _options.Context);
                configuration.HttpClientTimeout = TimeSpan.FromSeconds(Math.Max(1, _options.RequestTimeoutSeconds));
                _client = new k8s.Kubernetes(configuration);
                error = null;
                return _client;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogConfigurationLoadFailed(logger, exception);
                error = "Kubernetes client configuration could not be loaded.";
                return null;
            }
        }
    }

    private void EnsureOwnership(IDictionary<string, string>? labels, Guid environmentId, string namespaceName)
    {
        var expectedEnvironmentId = environmentId.ToString("D");
        if (labels is null ||
            !labels.TryGetValue(KubernetesResourceFactory.LabelManagedBy, out var managedBy) ||
            !string.Equals(managedBy, _options.ManagedBy, StringComparison.Ordinal) ||
            !labels.TryGetValue(KubernetesResourceFactory.LabelEnvironmentId, out var actualEnvironmentId) ||
            !string.Equals(actualEnvironmentId, expectedEnvironmentId, StringComparison.OrdinalIgnoreCase))
        {
            throw new KubernetesOwnershipException(
                $"Namespace '{namespaceName}' is not owned by CloudCrate environment '{expectedEnvironmentId}'.");
        }
    }

    private string BuildLabelSelector(Guid environmentId)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{KubernetesResourceFactory.LabelEnvironmentId}={environmentId:D},{KubernetesResourceFactory.LabelManagedBy}={_options.ManagedBy}");
    }

    private CancellationTokenSource CreateTimeoutSource(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.RequestTimeoutSeconds)));
        return source;
    }

    private static EnvironmentResourcesDto EmptyResources(DateTimeOffset observedAt, string error)
    {
        return new EnvironmentResourcesDto(
            false,
            error,
            observedAt,
            null,
            Array.Empty<DeploymentStatusDto>(),
            Array.Empty<PodStatusDto>(),
            Array.Empty<ServiceStatusDto>(),
            Array.Empty<IngressStatusDto>());
    }

    private static Dictionary<string, string> Merge(
        IDictionary<string, string>? existing,
        IDictionary<string, string>? desired)
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        if (existing is not null)
        {
            foreach (var pair in existing)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        if (desired is not null)
        {
            foreach (var pair in desired)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        return merged;
    }

    private static bool IsNotFound(HttpOperationException exception)
    {
        return exception.Response?.StatusCode == HttpStatusCode.NotFound;
    }

    private static ErrorCategory CategoryFor(Exception exception, ErrorCategory fallback)
    {
        return IsTransientFailure(exception)
            ? ErrorCategory.KubernetesApiUnavailable
            : fallback;
    }

    private static bool IsTransientFailure(Exception exception)
    {
        if (exception is HttpRequestException or IOException or TimeoutException)
        {
            return true;
        }

        if (exception is not HttpOperationException { Response.StatusCode: var statusCode })
        {
            return false;
        }

        return (statusCode is HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
                or HttpStatusCode.RequestTimeout
                or HttpStatusCode.TooManyRequests)
            || (int)statusCode >= 500;
    }

    private static DateTimeOffset? ToDateTimeOffset(DateTime? value)
    {
        return value.HasValue
            ? new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc))
            : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kubernetes API health check failed.")]
    private static partial void LogHealthCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kubernetes client configuration could not be loaded.")]
    private static partial void LogConfigurationLoadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kubernetes read request failed for namespace {Namespace}.")]
    private static partial void LogReadFailed(ILogger logger, string @namespace, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kubernetes write request failed for namespace {Namespace}.")]
    private static partial void LogWriteFailed(ILogger logger, string @namespace, Exception exception);
}
