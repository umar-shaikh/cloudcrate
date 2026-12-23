using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Kubernetes;

namespace CloudCrate.IntegrationTests;

public sealed class FakeKubernetesGateway : IKubernetesGateway
{
    public KubernetesHealth Health { get; set; } = new(
        Configured: false,
        Available: false,
        LatencyMs: null,
        Error: "Kubernetes integration is not configured.");

    public EnvironmentResourcesDto Resources { get; set; } = new(
        ClusterReachable: false,
        Error: "Kubernetes integration is not configured.",
        ObservedAt: DateTimeOffset.UnixEpoch,
        NamespacePhase: null,
        Deployments: [],
        Pods: [],
        Services: [],
        Ingresses: []);

    public EnvironmentEventsDto Events { get; set; } = new(
        ClusterReachable: false,
        Error: "Kubernetes integration is not configured.",
        Events: []);

    public EnvironmentLogsDto Logs { get; set; } = new(
        ClusterReachable: false,
        Error: "Kubernetes integration is not configured.",
        PodName: null,
        Container: null,
        Logs: null,
        Truncated: false);

    public EnvironmentKubernetesTarget? LastTarget { get; private set; }

    public string? LastPodName { get; private set; }

    public string? LastContainer { get; private set; }

    public int? LastTailLines { get; private set; }

    public void Reset()
    {
        Health = new KubernetesHealth(
            Configured: false,
            Available: false,
            LatencyMs: null,
            Error: "Kubernetes integration is not configured.");
        Resources = new EnvironmentResourcesDto(
            ClusterReachable: false,
            Error: "Kubernetes integration is not configured.",
            ObservedAt: DateTimeOffset.UnixEpoch,
            NamespacePhase: null,
            Deployments: [],
            Pods: [],
            Services: [],
            Ingresses: []);
        Events = new EnvironmentEventsDto(
            ClusterReachable: false,
            Error: "Kubernetes integration is not configured.",
            Events: []);
        Logs = new EnvironmentLogsDto(
            ClusterReachable: false,
            Error: "Kubernetes integration is not configured.",
            PodName: null,
            Container: null,
            Logs: null,
            Truncated: false);
        LastTarget = null;
        LastPodName = null;
        LastContainer = null;
        LastTailLines = null;
    }

    public Task<KubernetesHealth> CheckHealthAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(Health);
    }

    public Task ApplyEnvironmentAsync(EnvironmentDesiredSpec spec, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("The API must not mutate Kubernetes directly.");
    }

    public Task DeleteEnvironmentAsync(Guid environmentId, string namespaceName, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("The API must not mutate Kubernetes directly.");
    }

    public Task RestartDeploymentAsync(
        Guid environmentId,
        string namespaceName,
        DateTimeOffset restartedAt,
        CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("The API must not mutate Kubernetes directly.");
    }

    public Task<EnvironmentResourcesDto> GetResourcesAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken)
    {
        LastTarget = target;
        return Task.FromResult(Resources);
    }

    public Task<EnvironmentEventsDto> GetEventsAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken)
    {
        LastTarget = target;
        return Task.FromResult(Events);
    }

    public Task<EnvironmentLogsDto> GetLogsAsync(
        EnvironmentKubernetesTarget target,
        string? podName,
        string? container,
        int? tailLines,
        CancellationToken cancellationToken)
    {
        LastTarget = target;
        LastPodName = podName;
        LastContainer = container;
        LastTailLines = tailLines;
        return Task.FromResult(Logs);
    }
}
