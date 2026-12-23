namespace CloudCrate.Api.Contracts;

public sealed record LoginRequest(string? Key);

public sealed record CreateEnvironmentRequest(
    string? Name,
    string? ApplicationId,
    string? Version,
    string? Description,
    int? LifetimeMinutes);

public sealed record RedeployEnvironmentRequest(string? Version);

public sealed record ExtendEnvironmentRequest(int? AdditionalMinutes);

public sealed record AuthStatusResponse(bool Authenticated, string? User);

public sealed record HealthResponse(string Status, string Service, DateTimeOffset TimestampUtc);

public sealed record ReadinessResponse(
    string Status,
    string Database,
    long? DatabaseLatencyMs,
    DateTimeOffset TimestampUtc);
