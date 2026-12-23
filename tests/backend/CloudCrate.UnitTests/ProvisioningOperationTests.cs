using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;

namespace CloudCrate.UnitTests;

public sealed class ProvisioningOperationTests
{
    [Fact]
    public void Operation_StartRenewAndCompleteTracksLeaseLifecycle()
    {
        var now = DateTimeOffset.UtcNow;
        var operation = CreateOperation(now);

        Assert.Equal(OperationStatus.Pending, operation.Status);
        Assert.True(operation.IsActive);
        Assert.Equal(0, operation.AttemptCount);
        Assert.Equal(now, operation.AvailableAt);

        operation.Start(now.AddSeconds(1), TimeSpan.FromMinutes(2));
        Assert.Equal(OperationStatus.Running, operation.Status);
        Assert.Equal(1, operation.AttemptCount);
        Assert.Equal(now.AddSeconds(1), operation.StartedAt);
        Assert.Equal(now.AddSeconds(121), operation.LeaseExpiresAt);
        Assert.True(operation.IsActive);

        operation.RenewLease(now.AddSeconds(30), TimeSpan.FromMinutes(2));
        Assert.Equal(now.AddSeconds(150), operation.LeaseExpiresAt);

        operation.Complete(now.AddMinutes(1));
        Assert.Equal(OperationStatus.Succeeded, operation.Status);
        Assert.Equal(now.AddMinutes(1), operation.CompletedAt);
        Assert.Null(operation.LeaseExpiresAt);
        Assert.Null(operation.LastError);
        Assert.Null(operation.ErrorCategory);
        Assert.False(operation.IsActive);
    }

    [Fact]
    public void Operation_RetryableFailureRequeuesAndPermanentFailureTerminates()
    {
        var now = DateTimeOffset.UtcNow;
        var operation = CreateOperation(now);
        operation.Start(now, TimeSpan.FromMinutes(1));

        operation.Fail(
            ErrorCategory.KubernetesApiUnavailable,
            " transient outage ",
            now.AddSeconds(5),
            retryable: true,
            retryDelay: TimeSpan.FromSeconds(30));

        Assert.Equal(OperationStatus.Pending, operation.Status);
        Assert.True(operation.IsActive);
        Assert.Equal(1, operation.AttemptCount);
        Assert.Equal(now.AddSeconds(35), operation.AvailableAt);
        Assert.Equal("transient outage", operation.LastError);
        Assert.Equal(ErrorCategory.KubernetesApiUnavailable, operation.ErrorCategory);
        Assert.Null(operation.CompletedAt);
        Assert.Null(operation.LeaseExpiresAt);

        operation.Start(now.AddSeconds(35), TimeSpan.FromMinutes(1));
        operation.Fail(ErrorCategory.ProvisioningFailed, "manifest rejected", now.AddMinutes(1));

        Assert.Equal(OperationStatus.Failed, operation.Status);
        Assert.False(operation.IsActive);
        Assert.Equal(2, operation.AttemptCount);
        Assert.Equal(now.AddMinutes(1), operation.CompletedAt);
        Assert.Equal("manifest rejected", operation.LastError);
        Assert.Equal(ErrorCategory.ProvisioningFailed, operation.ErrorCategory);
    }

    [Fact]
    public void Operation_CancelAndInvalidTransitionsAreRejected()
    {
        var now = DateTimeOffset.UtcNow;
        var pending = CreateOperation(now);

        Assert.Throws<InvalidOperationException>(() => pending.Complete(now));
        Assert.Throws<InvalidOperationException>(() => pending.RenewLease(now, TimeSpan.FromMinutes(1)));
        Assert.Throws<InvalidOperationException>(() => pending.Fail(ErrorCategory.Unknown, "nope", now));
        Assert.Throws<ArgumentOutOfRangeException>(() => pending.Start(now, TimeSpan.Zero));

        pending.Start(now, TimeSpan.FromMinutes(1));
        pending.Cancel(now.AddSeconds(10));
        Assert.Equal(OperationStatus.Cancelled, pending.Status);
        Assert.Equal(now.AddSeconds(10), pending.CompletedAt);
        Assert.Null(pending.LeaseExpiresAt);
        Assert.False(pending.IsActive);
        Assert.Throws<InvalidOperationException>(() => pending.Cancel(now.AddSeconds(20)));

        var retryable = CreateOperation(now);
        retryable.Start(now, TimeSpan.FromMinutes(1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            retryable.Fail(ErrorCategory.Unknown, "nope", now, retryable: true, retryDelay: TimeSpan.FromSeconds(-1)));
        Assert.Equal(OperationStatus.Running, retryable.Status);
        Assert.Null(retryable.LastError);
    }

    private static ProvisioningOperation CreateOperation(DateTimeOffset now)
    {
        return new ProvisioningOperation(Guid.NewGuid(), Guid.NewGuid(), OperationKind.Provision, now);
    }
}
