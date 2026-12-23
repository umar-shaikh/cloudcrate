using CloudCrate.Domain.Enums;

namespace CloudCrate.Application.Contracts;

public sealed record OperationReferenceDto(
    Guid Id,
    OperationKind Kind,
    OperationStatus Status,
    int AttemptCount,
    DateTimeOffset CreatedAt,
    string? LastError);

public sealed record EnvironmentSummaryDto(
    Guid Id,
    string Name,
    EnvironmentStatus Status,
    string Namespace,
    string ApplicationId,
    string ApplicationName,
    string ApplicationVersion,
    string? Description,
    string? ApplicationUrl,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? DeletionRequestedAt,
    DateTimeOffset? DeletedAt,
    string? LastError,
    ErrorCategory? LastErrorCategory);

public sealed record EnvironmentDetailDto(
    Guid Id,
    string Name,
    EnvironmentStatus Status,
    string Namespace,
    string ApplicationId,
    string ApplicationName,
    string ApplicationVersion,
    string? Description,
    string? ApplicationUrl,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? DeletionRequestedAt,
    DateTimeOffset? DeletedAt,
    string? LastError,
    ErrorCategory? LastErrorCategory,
    OperationReferenceDto? ActiveOperation);

public sealed record EnvironmentListQuery(
    string? Search,
    EnvironmentStatus? Status,
    string? ApplicationId,
    int Page,
    int PageSize);
