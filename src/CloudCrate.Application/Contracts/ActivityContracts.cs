using CloudCrate.Domain.Enums;

namespace CloudCrate.Application.Contracts;

public sealed record ActivityDto(
    long Id,
    Guid? EnvironmentId,
    string? EnvironmentName,
    ActivityType Type,
    ActivitySeverity Severity,
    string Message,
    string? DetailsJson,
    DateTimeOffset CreatedAt);

public sealed record ActivityListQuery(
    ActivityType? Type,
    Guid? EnvironmentId,
    int Page,
    int PageSize);
