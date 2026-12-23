namespace CloudCrate.Application.Contracts;

public sealed record KubernetesHealth(
    bool Configured,
    bool Available,
    long? LatencyMs,
    string? Error);

public sealed record DeploymentStatusDto(
    string Name,
    int DesiredReplicas,
    int ReadyReplicas,
    int AvailableReplicas,
    int UpdatedReplicas,
    long ObservedGeneration,
    long Generation);

public sealed record PodStatusDto(
    string Name,
    string Phase,
    bool Ready,
    int RestartCount,
    DateTimeOffset? StartedAt,
    string? NodeName,
    string? Image = null);

public sealed record ServiceStatusDto(
    string Name,
    string? ClusterIP,
    IReadOnlyList<int> Ports);

public sealed record IngressStatusDto(
    string Name,
    string? Host,
    IReadOnlyList<string> Addresses);

public sealed record EnvironmentResourcesDto(
    bool ClusterReachable,
    string? Error,
    DateTimeOffset ObservedAt,
    string? NamespacePhase,
    IReadOnlyList<DeploymentStatusDto> Deployments,
    IReadOnlyList<PodStatusDto> Pods,
    IReadOnlyList<ServiceStatusDto> Services,
    IReadOnlyList<IngressStatusDto> Ingresses);

public sealed record EnvironmentEventDto(
    DateTimeOffset? LastTimestamp,
    string Type,
    string Reason,
    string Message,
    string? ObjectKind,
    string? ObjectName,
    int Count);

public sealed record EnvironmentEventsDto(
    bool ClusterReachable,
    string? Error,
    IReadOnlyList<EnvironmentEventDto> Events);

public sealed record EnvironmentLogsDto(
    bool ClusterReachable,
    string? Error,
    string? PodName,
    string? Container,
    string? Logs,
    bool Truncated);

public sealed record EnvironmentKubernetesTarget(
    Guid EnvironmentId,
    string EnvironmentName,
    string Namespace);
