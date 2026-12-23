using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Kubernetes;

namespace CloudCrate.IntegrationTests;

public sealed class FakeWorkerKubernetesGateway : IKubernetesGateway
{
    public List<EnvironmentDesiredSpec> Applied { get; } = [];

    public List<RestartCall> Restarts { get; } = [];

    public List<DeleteCall> Deletions { get; } = [];

    public int ResourceCalls { get; private set; }

    public Func<EnvironmentDesiredSpec, Task> ApplyHandler { get; set; } = _ => Task.CompletedTask;

    public Func<Guid, string, Task> DeleteHandler { get; set; } = (_, _) => Task.CompletedTask;

    public Func<Guid, string, DateTimeOffset, Task> RestartHandler { get; set; } = (_, _, _) => Task.CompletedTask;

    public Func<EnvironmentKubernetesTarget, EnvironmentResourcesDto> ResourcesHandler { get; set; } =
        _ => new EnvironmentResourcesDto(
            ClusterReachable: false,
            Error: "Kubernetes integration is not configured.",
            ObservedAt: DateTimeOffset.UtcNow,
            NamespacePhase: null,
            Deployments: [],
            Pods: [],
            Services: [],
            Ingresses: []);

    public Task<KubernetesHealth> CheckHealthAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(new KubernetesHealth(false, false, null, "Kubernetes integration is not configured."));
    }

    public async Task ApplyEnvironmentAsync(EnvironmentDesiredSpec spec, CancellationToken cancellationToken)
    {
        Applied.Add(spec);
        await ApplyHandler(spec);
    }

    public async Task DeleteEnvironmentAsync(
        Guid environmentId,
        string namespaceName,
        CancellationToken cancellationToken)
    {
        Deletions.Add(new DeleteCall(environmentId, namespaceName));
        await DeleteHandler(environmentId, namespaceName);
    }

    public async Task RestartDeploymentAsync(
        Guid environmentId,
        string namespaceName,
        DateTimeOffset restartedAt,
        CancellationToken cancellationToken)
    {
        Restarts.Add(new RestartCall(environmentId, namespaceName, restartedAt));
        await RestartHandler(environmentId, namespaceName, restartedAt);
    }

    public Task<EnvironmentResourcesDto> GetResourcesAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken)
    {
        ResourceCalls++;
        return Task.FromResult(ResourcesHandler(target));
    }

    public Task<EnvironmentEventsDto> GetEventsAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(new EnvironmentEventsDto(false, "Not supported by the worker test gateway.", []));
    }

    public Task<EnvironmentLogsDto> GetLogsAsync(
        EnvironmentKubernetesTarget target,
        string? podName,
        string? container,
        int? tailLines,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(new EnvironmentLogsDto(
            false,
            "Not supported by the worker test gateway.",
            null,
            null,
            null,
            false));
    }
}

public sealed record DeleteCall(Guid EnvironmentId, string NamespaceName);

public sealed record RestartCall(Guid EnvironmentId, string NamespaceName, DateTimeOffset RestartedAt);
