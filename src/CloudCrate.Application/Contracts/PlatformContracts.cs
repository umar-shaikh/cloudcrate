namespace CloudCrate.Application.Contracts;

public sealed record PlatformLimitsDto(
    int MinLifetimeMinutes,
    int DefaultLifetimeMinutes,
    int MaxLifetimeDays,
    int MaxEnvironmentNameLength,
    int MaxPageSize);

public sealed record ComponentStatusDto(
    string Status,
    string? Detail,
    long? LatencyMs);

public sealed record PlatformComponentsDto(
    ComponentStatusDto Database,
    ComponentStatusDto Kubernetes);

public sealed record PlatformInfoDto(
    string Service,
    string Version,
    string InformationalVersion,
    string Commit,
    string BuildTime,
    string Environment,
    DateTimeOffset ServerTimeUtc,
    PlatformLimitsDto Limits,
    PlatformComponentsDto Components);
