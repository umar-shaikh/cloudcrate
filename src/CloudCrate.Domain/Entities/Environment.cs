using CloudCrate.Domain.Enums;

namespace CloudCrate.Domain.Entities;

public sealed class Environment
{
    private Environment()
    {
    }

    public Environment(
        Guid id,
        string name,
        string namespaceName,
        string applicationId,
        Guid applicationVersionId,
        string? description,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
    {
        if (expiresAt <= createdAt)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAt), "Expiration must be after creation.");
        }

        Id = id;
        Name = name;
        Namespace = namespaceName;
        ApplicationId = applicationId;
        ApplicationVersionId = applicationVersionId;
        Description = description;
        CreatedAt = createdAt.ToUniversalTime();
        UpdatedAt = CreatedAt;
        ExpiresAt = expiresAt.ToUniversalTime();
        Status = EnvironmentStatus.Pending;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Namespace { get; private set; } = string.Empty;

    public string ApplicationId { get; private set; } = string.Empty;

    public Guid ApplicationVersionId { get; private set; }

    public EnvironmentStatus Status { get; private set; }

    public string? Description { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? ReadyAt { get; private set; }

    public DateTimeOffset? DeletionRequestedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public string? LastError { get; private set; }

    public ErrorCategory? LastErrorCategory { get; private set; }

    public uint Version { get; private set; }

    public void MarkProvisioning(DateTimeOffset at)
    {
        EnsureTransition(EnvironmentStatus.Provisioning);
        Status = EnvironmentStatus.Provisioning;
        UpdatedAt = at.ToUniversalTime();
    }

    public void MarkReady(DateTimeOffset at)
    {
        EnsureTransition(EnvironmentStatus.Ready);
        var timestamp = at.ToUniversalTime();
        Status = EnvironmentStatus.Ready;
        ReadyAt ??= timestamp;
        LastError = null;
        LastErrorCategory = null;
        UpdatedAt = timestamp;
    }

    public void MarkFailed(ErrorCategory category, string error, DateTimeOffset at)
    {
        EnsureTransition(EnvironmentStatus.Failed);
        if (string.IsNullOrWhiteSpace(error))
        {
            throw new ArgumentException("An error message is required.", nameof(error));
        }

        Status = EnvironmentStatus.Failed;
        LastErrorCategory = category;
        LastError = error;
        UpdatedAt = at.ToUniversalTime();
    }

    public void MarkExpired(DateTimeOffset at)
    {
        EnsureTransition(EnvironmentStatus.Expired);
        Status = EnvironmentStatus.Expired;
        UpdatedAt = at.ToUniversalTime();
    }

    public void RequestDeletion(DateTimeOffset at)
    {
        EnsureTransition(EnvironmentStatus.Deleting);
        var timestamp = at.ToUniversalTime();
        Status = EnvironmentStatus.Deleting;
        DeletionRequestedAt ??= timestamp;
        UpdatedAt = timestamp;
    }

    public void MarkDeleted(DateTimeOffset at)
    {
        EnsureTransition(EnvironmentStatus.Deleted);
        var timestamp = at.ToUniversalTime();
        Status = EnvironmentStatus.Deleted;
        DeletedAt = timestamp;
        LastError = null;
        LastErrorCategory = null;
        UpdatedAt = timestamp;
    }

    public void RecordCleanupFailure(ErrorCategory category, string error, DateTimeOffset at)
    {
        if (Status != EnvironmentStatus.Deleting)
        {
            throw new InvalidOperationException($"Cannot record a cleanup failure in status '{Status}'.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        LastErrorCategory = category;
        LastError = error.Trim();
        UpdatedAt = at.ToUniversalTime();
    }

    public void Extend(DateTimeOffset newExpiresAt, DateTimeOffset at)
    {
        if (Status is not (EnvironmentStatus.Ready or EnvironmentStatus.Failed))
        {
            throw new InvalidOperationException($"Cannot extend an environment in status '{Status}'.");
        }

        var timestamp = at.ToUniversalTime();
        var normalizedExpiry = newExpiresAt.ToUniversalTime();
        if (normalizedExpiry <= ExpiresAt || normalizedExpiry <= timestamp)
        {
            throw new ArgumentOutOfRangeException(nameof(newExpiresAt), "New expiration must be in the future and after the current expiration.");
        }

        ExpiresAt = normalizedExpiry;
        UpdatedAt = timestamp;
    }

    public void ChangeApplicationVersion(Guid applicationVersionId, DateTimeOffset at)
    {
        if (Status is not (EnvironmentStatus.Ready or EnvironmentStatus.Failed))
        {
            throw new InvalidOperationException($"Cannot change the application version of an environment in status '{Status}'.");
        }

        if (applicationVersionId == Guid.Empty)
        {
            throw new ArgumentException("An application version id is required.", nameof(applicationVersionId));
        }

        ApplicationVersionId = applicationVersionId;
        UpdatedAt = at.ToUniversalTime();
    }

    private void EnsureTransition(EnvironmentStatus target)
    {
        EnvironmentLifecycle.EnsureTransition(Status, target);
    }
}
