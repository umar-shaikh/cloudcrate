using CloudCrate.Domain.Enums;

namespace CloudCrate.Domain.Entities;

public sealed class ProvisioningOperation
{
    private ProvisioningOperation()
    {
    }

    public ProvisioningOperation(Guid id, Guid environmentId, OperationKind kind, DateTimeOffset createdAt)
    {
        var timestamp = createdAt.ToUniversalTime();
        Id = id;
        EnvironmentId = environmentId;
        Kind = kind;
        Status = OperationStatus.Pending;
        AvailableAt = timestamp;
        CreatedAt = timestamp;
        UpdatedAt = timestamp;
    }

    public Guid Id { get; private set; }

    public Guid EnvironmentId { get; private set; }

    public OperationKind Kind { get; private set; }

    public OperationStatus Status { get; private set; }

    public int AttemptCount { get; private set; }

    public DateTimeOffset AvailableAt { get; private set; }

    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public string? LastError { get; private set; }

    public ErrorCategory? ErrorCategory { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public bool IsActive => Status is OperationStatus.Pending or OperationStatus.Running;

    public void Start(DateTimeOffset at, TimeSpan leaseDuration)
    {
        if (Status != OperationStatus.Pending)
        {
            throw new InvalidOperationException($"Cannot start an operation in status '{Status}'.");
        }

        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), "Lease duration must be positive.");
        }

        var timestamp = at.ToUniversalTime();
        Status = OperationStatus.Running;
        AttemptCount++;
        StartedAt ??= timestamp;
        LeaseExpiresAt = timestamp.Add(leaseDuration);
        UpdatedAt = timestamp;
    }

    public void RenewLease(DateTimeOffset at, TimeSpan leaseDuration)
    {
        if (Status != OperationStatus.Running)
        {
            throw new InvalidOperationException($"Cannot renew the lease of an operation in status '{Status}'.");
        }

        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), "Lease duration must be positive.");
        }

        var timestamp = at.ToUniversalTime();
        LeaseExpiresAt = timestamp.Add(leaseDuration);
        UpdatedAt = timestamp;
    }

    public void Complete(DateTimeOffset at)
    {
        if (Status != OperationStatus.Running)
        {
            throw new InvalidOperationException($"Cannot complete an operation in status '{Status}'.");
        }

        var timestamp = at.ToUniversalTime();
        Status = OperationStatus.Succeeded;
        CompletedAt = timestamp;
        LeaseExpiresAt = null;
        LastError = null;
        ErrorCategory = null;
        UpdatedAt = timestamp;
    }

    public void Fail(
        ErrorCategory category,
        string error,
        DateTimeOffset at,
        bool retryable = false,
        TimeSpan? retryDelay = null)
    {
        if (Status != OperationStatus.Running)
        {
            throw new InvalidOperationException($"Cannot fail an operation in status '{Status}'.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        if (retryable && retryDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retryDelay), "Retry delay cannot be negative.");
        }

        var timestamp = at.ToUniversalTime();
        LastError = error.Trim();
        ErrorCategory = category;
        LeaseExpiresAt = null;
        UpdatedAt = timestamp;

        if (retryable)
        {
            var delay = retryDelay ?? TimeSpan.Zero;
            Status = OperationStatus.Pending;
            AvailableAt = timestamp.Add(delay);
            return;
        }

        Status = OperationStatus.Failed;
        CompletedAt = timestamp;
    }

    public void Cancel(DateTimeOffset at)
    {
        if (Status is not (OperationStatus.Pending or OperationStatus.Running))
        {
            throw new InvalidOperationException($"Cannot cancel an operation in status '{Status}'.");
        }

        var timestamp = at.ToUniversalTime();
        Status = OperationStatus.Cancelled;
        CompletedAt = timestamp;
        LeaseExpiresAt = null;
        UpdatedAt = timestamp;
    }
}
