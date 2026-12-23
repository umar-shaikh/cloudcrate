using CloudCrate.Domain;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using EnvironmentEntity = CloudCrate.Domain.Entities.Environment;

namespace CloudCrate.UnitTests;

public sealed class EnvironmentLifecycleTests
{
    [Theory]
    [InlineData(EnvironmentStatus.Pending, EnvironmentStatus.Provisioning, true)]
    [InlineData(EnvironmentStatus.Pending, EnvironmentStatus.Ready, false)]
    [InlineData(EnvironmentStatus.Provisioning, EnvironmentStatus.Ready, true)]
    [InlineData(EnvironmentStatus.Provisioning, EnvironmentStatus.Failed, true)]
    [InlineData(EnvironmentStatus.Ready, EnvironmentStatus.Failed, true)]
    [InlineData(EnvironmentStatus.Ready, EnvironmentStatus.Provisioning, true)]
    [InlineData(EnvironmentStatus.Ready, EnvironmentStatus.Expired, true)]
    [InlineData(EnvironmentStatus.Failed, EnvironmentStatus.Ready, true)]
    [InlineData(EnvironmentStatus.Expired, EnvironmentStatus.Deleting, true)]
    [InlineData(EnvironmentStatus.Deleting, EnvironmentStatus.Deleted, true)]
    [InlineData(EnvironmentStatus.Deleted, EnvironmentStatus.Provisioning, false)]
    public void CanTransition_EnforcesLifecycleGraph(
        EnvironmentStatus from,
        EnvironmentStatus to,
        bool expected)
    {
        Assert.Equal(expected, EnvironmentLifecycle.CanTransition(from, to));
    }

    [Fact]
    public void Environment_TransitionsFromPendingThroughProvisioningToReady()
    {
        var now = DateTimeOffset.UtcNow;
        var environment = CreateEnvironment(now);

        environment.MarkProvisioning(now);
        environment.MarkReady(now.AddSeconds(5));

        Assert.Equal(EnvironmentStatus.Ready, environment.Status);
        Assert.Equal(now.AddSeconds(5), environment.ReadyAt);
        Assert.Null(environment.LastError);
    }

    [Fact]
    public void Environment_MarkFailedStoresCategoryAndCanBeRecoveredByRedeploy()
    {
        var now = DateTimeOffset.UtcNow;
        var environment = CreateEnvironment(now);
        environment.MarkProvisioning(now);

        environment.MarkFailed(ErrorCategory.ReadinessTimeout, "Readiness timed out", now.AddMinutes(1));
        Assert.Equal(EnvironmentStatus.Failed, environment.Status);
        Assert.Equal(ErrorCategory.ReadinessTimeout, environment.LastErrorCategory);

        environment.MarkProvisioning(now.AddMinutes(2));
        environment.MarkReady(now.AddMinutes(3));

        Assert.Equal(EnvironmentStatus.Ready, environment.Status);
        Assert.Null(environment.LastError);
        Assert.Null(environment.LastErrorCategory);
    }

    [Fact]
    public void Environment_RejectsInvalidTransition()
    {
        var now = DateTimeOffset.UtcNow;
        var environment = CreateEnvironment(now);
        environment.MarkProvisioning(now);
        environment.MarkReady(now);

        Assert.Throws<InvalidOperationException>(() => environment.MarkDeleted(now));

        environment.MarkExpired(now.AddMinutes(1));
        Assert.Equal(EnvironmentStatus.Expired, environment.Status);
        Assert.Throws<InvalidOperationException>(() => environment.MarkProvisioning(now.AddMinutes(2)));
    }

    [Fact]
    public void Environment_ExtendRequiresFutureExpirationInAllowedState()
    {
        var now = DateTimeOffset.UtcNow;
        var environment = CreateEnvironment(now);
        environment.MarkProvisioning(now);
        environment.MarkReady(now);

        environment.Extend(now.AddDays(2), now);

        Assert.Equal(now.AddDays(2), environment.ExpiresAt);
        Assert.Throws<ArgumentOutOfRangeException>(() => environment.Extend(now.AddDays(1), now));
        Assert.Throws<ArgumentOutOfRangeException>(() => environment.Extend(now.AddDays(3), now.AddDays(4)));
    }

    [Fact]
    public void Environment_ChangeApplicationVersionRequiresAllowedStateAndNonEmptyVersion()
    {
        var now = DateTimeOffset.UtcNow;
        var environment = CreateEnvironment(now);
        var newVersion = Guid.NewGuid();

        Assert.Throws<InvalidOperationException>(() =>
            environment.ChangeApplicationVersion(newVersion, now));

        environment.MarkProvisioning(now);
        environment.MarkReady(now);
        Assert.Throws<ArgumentException>(() =>
            environment.ChangeApplicationVersion(Guid.Empty, now));

        environment.ChangeApplicationVersion(newVersion, now.AddMinutes(1));
        Assert.Equal(newVersion, environment.ApplicationVersionId);
        Assert.Equal(now.AddMinutes(1), environment.UpdatedAt);
    }

    [Fact]
    public void Environment_RecordCleanupFailureRequiresDeletingAndClearsOnDeleted()
    {
        var now = DateTimeOffset.UtcNow;
        var environment = CreateEnvironment(now);
        environment.MarkProvisioning(now);
        environment.MarkReady(now);

        Assert.Throws<InvalidOperationException>(() =>
            environment.RecordCleanupFailure(ErrorCategory.CleanupFailed, "failed", now));

        environment.RequestDeletion(now.AddMinutes(1));
        Assert.Throws<ArgumentException>(() =>
            environment.RecordCleanupFailure(ErrorCategory.CleanupFailed, " ", now));
        environment.RecordCleanupFailure(
            ErrorCategory.CleanupFailed,
            " namespace finalizer stuck ",
            now.AddMinutes(2));

        Assert.Equal(EnvironmentStatus.Deleting, environment.Status);
        Assert.Equal(ErrorCategory.CleanupFailed, environment.LastErrorCategory);
        Assert.Equal("namespace finalizer stuck", environment.LastError);
        Assert.Equal(now.AddMinutes(2), environment.UpdatedAt);

        environment.MarkDeleted(now.AddMinutes(3));
        Assert.Null(environment.LastError);
        Assert.Null(environment.LastErrorCategory);
    }

    private static EnvironmentEntity CreateEnvironment(DateTimeOffset now)
    {
        return new EnvironmentEntity(
            Guid.NewGuid(),
            "checkout",
            "cc-checkout-abc123",
            "sample-app",
            Guid.NewGuid(),
            "test environment",
            now,
            now.AddHours(1));
    }
}
