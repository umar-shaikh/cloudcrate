using CloudCrate.Application.Kubernetes;
using CloudCrate.Infrastructure.Kubernetes;

namespace CloudCrate.UnitTests;

public sealed class KubernetesResourceFactoryTests
{
    private static readonly Guid EnvironmentId = Guid.Parse("5b5e7c62-7348-4e64-9b1f-5d4b1f7c0a11");

    [Fact]
    public void CreateDeployment_ConfiguresOwnershipSecurityResourcesAndProbes()
    {
        var spec = CreateSpec();

        var deployment = KubernetesResourceFactory.CreateDeployment(spec);

        Assert.Equal("apps/v1", deployment.ApiVersion);
        Assert.Equal("Deployment", deployment.Kind);
        Assert.Equal(KubernetesResourceFactory.DeploymentName, deployment.Metadata?.Name);
        Assert.Equal(spec.Namespace, deployment.Metadata?.NamespaceProperty);
        Assert.Equal(spec.ManagedBy, deployment.Metadata?.Labels?[KubernetesResourceFactory.LabelManagedBy]);
        Assert.Equal(EnvironmentId.ToString("D"), deployment.Metadata?.Labels?[KubernetesResourceFactory.LabelEnvironmentId]);
        Assert.Equal(spec.ApplicationVersion, deployment.Metadata?.Annotations?[KubernetesResourceFactory.AnnotationApplicationVersion]);
        Assert.Equal(spec.Replicas, deployment.Spec?.Replicas);
        Assert.Equal(300, deployment.Spec?.ProgressDeadlineSeconds);
        Assert.Equal(3, deployment.Spec?.RevisionHistoryLimit);
        Assert.Equal("RollingUpdate", deployment.Spec?.Strategy?.Type);
        Assert.Equal("0", deployment.Spec?.Strategy?.RollingUpdate?.MaxUnavailable?.ToString());
        Assert.Equal("1", deployment.Spec?.Strategy?.RollingUpdate?.MaxSurge?.ToString());
        Assert.Equal(EnvironmentId.ToString("D"), deployment.Spec?.Selector?.MatchLabels?[KubernetesResourceFactory.LabelEnvironmentId]);

        var podSpec = deployment.Spec?.Template?.Spec;
        Assert.NotNull(podSpec);
        Assert.False(podSpec.AutomountServiceAccountToken);
        Assert.Equal(20, podSpec.TerminationGracePeriodSeconds);
        Assert.True(podSpec.SecurityContext?.RunAsNonRoot);
        Assert.Equal("RuntimeDefault", podSpec.SecurityContext?.SeccompProfile?.Type);

        var container = Assert.Single(podSpec.Containers);
        Assert.Equal("app", container.Name);
        Assert.Equal(spec.Image, container.Image);
        Assert.Equal(spec.ImagePullPolicy, container.ImagePullPolicy);
        var port = Assert.Single(container.Ports);
        Assert.Equal("http", port.Name);
        Assert.Equal(spec.ContainerPort, port.ContainerPort);
        Assert.Equal("TCP", port.Protocol);
        Assert.Equal(KubernetesResourceFactory.ConfigMapName, container.EnvFrom?[0].ConfigMapRef?.Name);
        Assert.Equal("/healthz", container.StartupProbe?.HttpGet?.Path);
        Assert.Equal("/healthz", container.LivenessProbe?.HttpGet?.Path);
        Assert.Equal("/readyz", container.ReadinessProbe?.HttpGet?.Path);
        Assert.NotNull(container.SecurityContext);
        Assert.True(container.SecurityContext.RunAsNonRoot);
        Assert.False(container.SecurityContext.AllowPrivilegeEscalation);
        Assert.True(container.SecurityContext.ReadOnlyRootFilesystem);
        Assert.Contains("ALL", container.SecurityContext.Capabilities?.Drop ?? []);
        Assert.Equal("50m", container.Resources?.Requests?["cpu"].ToString());
        Assert.Equal("64Mi", container.Resources?.Requests?["memory"].ToString());
        Assert.Equal("250m", container.Resources?.Limits?["cpu"].ToString());
        Assert.Equal("160Mi", container.Resources?.Limits?["memory"].ToString());
    }

    [Fact]
    public void CreateNamespaceAndNetworkPolicy_ApplyOwnershipLockdownAndRestrictedProfile()
    {
        var spec = CreateSpec();

        var namespaceResource = KubernetesResourceFactory.CreateNamespace(spec);
        var networkPolicy = KubernetesResourceFactory.CreateNetworkPolicy(spec);

        Assert.Equal(spec.Namespace, namespaceResource.Metadata?.Name);
        Assert.Equal(spec.ManagedBy, namespaceResource.Metadata?.Labels?[KubernetesResourceFactory.LabelManagedBy]);
        Assert.Equal("restricted", namespaceResource.Metadata?.Labels?["pod-security.kubernetes.io/enforce"]);
        Assert.Equal("restricted", namespaceResource.Metadata?.Labels?["pod-security.kubernetes.io/audit"]);
        Assert.Equal("restricted", namespaceResource.Metadata?.Labels?["pod-security.kubernetes.io/warn"]);

        Assert.Equal("Ingress", networkPolicy.Spec?.PolicyTypes?[0]);
        Assert.Equal("Egress", networkPolicy.Spec?.PolicyTypes?[1]);
        Assert.Equal(EnvironmentId.ToString("D"), networkPolicy.Spec?.PodSelector?.MatchLabels?[KubernetesResourceFactory.LabelEnvironmentId]);

        var ingressRule = Assert.Single(networkPolicy.Spec?.Ingress ?? []);
        var ingressPeer = Assert.Single(ingressRule.FromProperty);
        Assert.NotNull(ingressPeer.NamespaceSelector);
        Assert.Empty(ingressPeer.NamespaceSelector.MatchLabels ?? new Dictionary<string, string>());
        var ingressPort = Assert.Single(ingressRule.Ports);
        Assert.Equal("TCP", ingressPort.Protocol);
        Assert.Equal(spec.ContainerPort, ingressPort.Port.ToInt());

        var egressRule = Assert.Single(networkPolicy.Spec?.Egress ?? []);
        var egressPeer = Assert.Single(egressRule.To);
        Assert.Equal("kube-system", egressPeer.NamespaceSelector?.MatchLabels?["kubernetes.io/metadata.name"]);
        Assert.Equal(2, egressRule.Ports.Count);
        Assert.Contains(egressRule.Ports, port => port.Protocol == "UDP" && port.Port.ToInt() == 53);
        Assert.Contains(egressRule.Ports, port => port.Protocol == "TCP" && port.Port.ToInt() == 53);
    }

    [Fact]
    public void CreateSupportingResources_AreConsistentWithDesiredSpec()
    {
        var spec = CreateSpec();

        var configMap = KubernetesResourceFactory.CreateConfigMap(spec);
        var quota = KubernetesResourceFactory.CreateResourceQuota(spec);
        var limitRange = KubernetesResourceFactory.CreateLimitRange(spec);
        var service = KubernetesResourceFactory.CreateService(spec);
        var ingress = KubernetesResourceFactory.CreateIngress(spec);

        Assert.Equal(spec.EnvironmentName, configMap.Data?["ENVIRONMENT_NAME"]);
        Assert.Equal(spec.ApplicationVersion, configMap.Data?["APPLICATION_VERSION"]);
        Assert.Equal("0", quota.Spec?.Hard?["persistentvolumeclaims"].ToString());
        Assert.Equal("10", quota.Spec?.Hard?["pods"].ToString());

        var limit = Assert.Single(limitRange.Spec?.Limits ?? []);
        Assert.Equal("Container", limit.Type);
        Assert.Equal("250m", limit.DefaultProperty?["cpu"].ToString());
        Assert.Equal("64Mi", limit.DefaultRequest?["memory"].ToString());
        Assert.Equal("256Mi", limit.Max?["memory"].ToString());

        Assert.Equal("ClusterIP", service.Spec?.Type);
        Assert.Equal(EnvironmentId.ToString("D"), service.Spec?.Selector?[KubernetesResourceFactory.LabelEnvironmentId]);
        var servicePort = Assert.Single(service.Spec?.Ports ?? []);
        Assert.Equal(80, servicePort.Port);
        Assert.Equal("http", servicePort.TargetPort?.ToString());

        Assert.Equal(spec.IngressClassName, ingress.Spec?.IngressClassName);
        Assert.Equal("false", ingress.Metadata?.Annotations?["nginx.ingress.kubernetes.io/ssl-redirect"]);
        var rule = Assert.Single(ingress.Spec?.Rules ?? []);
        Assert.Equal(spec.Host, rule.Host);
        var path = Assert.Single(rule.Http?.Paths ?? []);
        Assert.Equal("/", path.Path);
        Assert.Equal("Prefix", path.PathType);
        Assert.Equal(KubernetesResourceFactory.ServiceName, path.Backend?.Service?.Name);
        Assert.Equal(80, path.Backend?.Service?.Port?.Number);
    }

    private static EnvironmentDesiredSpec CreateSpec()
    {
        return new EnvironmentDesiredSpec(
            EnvironmentId,
            "checkout",
            "cc-checkout-abc123",
            "cc-checkout-abc123.apps.test",
            "sample-app",
            "Sample Application",
            "1.1.0",
            "registry.test/cloudcrate-sample-app:1.1.0",
            8080,
            1,
            "50m",
            "64Mi",
            "250m",
            "160Mi",
            "/healthz",
            "/readyz",
            "cloudcrate",
            "nginx",
            "IfNotPresent");
    }
}
