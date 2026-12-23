namespace CloudCrate.Application.Contracts;

public sealed record ApplicationVersionDto(
    Guid Id,
    string Version,
    string ImageRepository,
    string ImageTag,
    int Port,
    int Replicas,
    string CpuRequest,
    string MemoryRequest,
    string CpuLimit,
    string MemoryLimit,
    string HealthPath,
    string ReadinessPath,
    bool IsDefault);

public sealed record ApplicationDto(
    string Id,
    string Name,
    string Description,
    string RepositoryUrl,
    DateTimeOffset CreatedAt,
    IReadOnlyList<ApplicationVersionDto> Versions);
