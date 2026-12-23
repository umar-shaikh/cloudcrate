using System.Text.Json;
using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Kubernetes;
using CloudCrate.Application.Options;
using CloudCrate.Domain;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Kubernetes;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Processing;

public sealed partial class OperationProcessor(
    CloudCrateDbContext db,
    IKubernetesGateway gateway,
    IOptions<WorkerOptions> workerOptions,
    IOptions<EnvironmentUrlOptions> urlOptions,
    IOptions<KubernetesOptions> kubernetesOptions,
    TimeProvider timeProvider,
    ILogger<OperationProcessor> logger)
{
    private const int MaxErrorLength = 2000;
    private const int MaxActivityMessageLength = 1000;

    private WorkerOptions Options => workerOptions.Value;

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var (claim, handled) = await ClaimAsync(cancellationToken);
        if (handled)
        {
            return true;
        }

        if (claim is null)
        {
            return false;
        }

        try
        {
            var executed = await ExecuteAsync(claim, cancellationToken);
            if (executed)
            {
                await CompleteAsync(claim, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await FailAsync(claim, exception, cancellationToken);
        }

        return true;
    }

    private async Task<(OperationClaim? Claim, bool Handled)> ClaimAsync(CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var operationId = await db.Database.SqlQueryRaw<Guid>(
            """
            SELECT o.id AS "Value"
            FROM provisioning_operations AS o
            WHERE (o.status = 'Pending' AND o.available_at <= {0})
               OR (o.status = 'Running' AND o.lease_expires_at IS NOT NULL AND o.lease_expires_at <= {0})
            ORDER BY o.available_at, o.created_at
            LIMIT 1
            FOR UPDATE SKIP LOCKED
            """,
            now).SingleOrDefaultAsync(cancellationToken);

        if (operationId == Guid.Empty)
        {
            return (null, false);
        }

        var operation = await db.ProvisioningOperations.SingleAsync(o => o.Id == operationId, cancellationToken);
        var environment = await db.Environments.SingleAsync(e => e.Id == operation.EnvironmentId, cancellationToken);
        var maxAttempts = Math.Max(1, Options.MaxOperationAttempts);

        if (operation.Status == OperationStatus.Running)
        {
            const string leaseError = "Operation lease expired before completion.";
            if (operation.AttemptCount >= maxAttempts)
            {
                operation.Fail(ErrorCategory.Unknown, leaseError, now);
                ApplyTerminalFailure(environment, operation, ErrorCategory.Unknown, leaseError, now);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                LogOperationFailed(logger, operation.Id, environment.Id);
                return (null, true);
            }

            operation.Fail(
                ErrorCategory.Unknown,
                leaseError,
                now,
                retryable: true,
                retryDelay: TimeSpan.Zero);
            LogStaleLeaseReclaimed(logger, operation.Id, operation.AttemptCount);
        }

        operation.Start(now, LeaseDuration());
        var stateError = PrepareEnvironment(environment, operation.Kind, now);
        if (stateError is not null)
        {
            operation.Fail(ErrorCategory.Unknown, stateError, now);
            ApplyTerminalFailure(environment, operation, ErrorCategory.Unknown, stateError, now);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            LogOperationFailed(logger, operation.Id, environment.Id);
            return (null, true);
        }

        if (operation.Kind != OperationKind.Delete && operation.AttemptCount == 1)
        {
            db.ActivityLogs.Add(new ActivityLog(
                environment.Id,
                environment.Name,
                ActivityType.ProvisioningStarted,
                ActivitySeverity.Info,
                Truncate($"Provisioning operation '{operation.Kind}' started for environment '{environment.Name}'.", MaxActivityMessageLength),
                JsonSerializer.Serialize(new
                {
                    environmentId = environment.Id,
                    operationId = operation.Id,
                    kind = operation.Kind.ToString(),
                    attempt = operation.AttemptCount
                }),
                now));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogOperationClaimed(logger, operation.Id, environment.Id, operation.AttemptCount);
        return (new OperationClaim(operation.Id, environment.Id, operation.Kind, operation.AttemptCount), false);
    }

    private async Task<bool> ExecuteAsync(OperationClaim claim, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var environment = await db.Environments
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == claim.EnvironmentId, cancellationToken);
        if (environment is null)
        {
            throw new KubernetesGatewayException(
                "The environment no longer exists.",
                ErrorCategory.ProvisioningFailed);
        }

        var target = new EnvironmentKubernetesTarget(environment.Id, environment.Name, environment.Namespace);

        if (claim.Kind == OperationKind.Delete)
        {
            await gateway.DeleteEnvironmentAsync(environment.Id, environment.Namespace, cancellationToken);
            return await WaitForDeletedAsync(claim, target, cancellationToken);
        }

        var application = await db.Applications
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == environment.ApplicationId, cancellationToken);
        var version = await db.ApplicationVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == environment.ApplicationVersionId, cancellationToken);
        if (application is null || version is null)
        {
            throw new KubernetesGatewayException(
                "The environment's application or application version is no longer available.",
                ErrorCategory.ProvisioningFailed);
        }

        var spec = EnvironmentSpecPlanner.Create(
            environment,
            application,
            version,
            urlOptions.Value,
            kubernetesOptions.Value);

        if (claim.Kind == OperationKind.Restart)
        {
            await gateway.RestartDeploymentAsync(
                environment.Id,
                environment.Namespace,
                timeProvider.GetUtcNow(),
                cancellationToken);
        }
        else
        {
            await gateway.ApplyEnvironmentAsync(spec, cancellationToken);
        }

        return await WaitForReadyAsync(claim, target, spec, cancellationToken);
    }

    private async Task<bool> WaitForReadyAsync(
        OperationClaim claim,
        EnvironmentKubernetesTarget target,
        EnvironmentDesiredSpec spec,
        CancellationToken cancellationToken)
    {
        var timeout = Positive(Options.ReadinessTimeout, TimeSpan.FromMinutes(5));
        var pollInterval = Positive(Options.ReadinessPollInterval, TimeSpan.FromSeconds(3));
        var replicas = Math.Max(1, spec.Replicas);
        var deadline = timeProvider.GetUtcNow().Add(timeout);

        while (true)
        {
            var resources = await gateway.GetResourcesAsync(target, cancellationToken);
            if (!resources.ClusterReachable)
            {
                throw new KubernetesGatewayException(
                    resources.Error ?? "Kubernetes API is unavailable.",
                    ErrorCategory.KubernetesApiUnavailable);
            }

            if (IsReady(resources, replicas, spec.Image))
            {
                return true;
            }

            if (timeProvider.GetUtcNow() >= deadline)
            {
                throw new KubernetesGatewayException(
                    FormattableString.Invariant(
                        $"Environment '{target.EnvironmentName}' did not become ready within {timeout.TotalSeconds:0.#} seconds."),
                    ErrorCategory.ReadinessTimeout);
            }

            if (!await TryRenewLeaseAsync(claim, cancellationToken))
            {
                return false;
            }

            await Task.Delay(pollInterval, timeProvider, cancellationToken);
        }
    }

    private async Task<bool> WaitForDeletedAsync(
        OperationClaim claim,
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken)
    {
        var timeout = Positive(Options.CleanupTimeout, TimeSpan.FromMinutes(5));
        var pollInterval = Positive(Options.CleanupPollInterval, TimeSpan.FromSeconds(3));
        var deadline = timeProvider.GetUtcNow().Add(timeout);

        while (true)
        {
            var resources = await gateway.GetResourcesAsync(target, cancellationToken);
            if (!resources.ClusterReachable)
            {
                throw new KubernetesGatewayException(
                    resources.Error ?? "Kubernetes API is unavailable.",
                    ErrorCategory.KubernetesApiUnavailable);
            }

            if (string.Equals(resources.NamespacePhase, "Missing", StringComparison.Ordinal))
            {
                return true;
            }

            if (timeProvider.GetUtcNow() >= deadline)
            {
                throw new KubernetesGatewayException(
                    FormattableString.Invariant(
                        $"Namespace '{target.Namespace}' was not deleted within {timeout.TotalSeconds:0.#} seconds."),
                    ErrorCategory.CleanupFailed);
            }

            if (!await TryRenewLeaseAsync(claim, cancellationToken))
            {
                return false;
            }

            await Task.Delay(pollInterval, timeProvider, cancellationToken);
        }
    }

    private async Task<bool> TryRenewLeaseAsync(OperationClaim claim, CancellationToken cancellationToken)
    {
        var operation = await db.ProvisioningOperations
            .SingleOrDefaultAsync(o => o.Id == claim.OperationId, cancellationToken);
        if (operation is null ||
            operation.Status != OperationStatus.Running ||
            operation.AttemptCount != claim.AttemptCount)
        {
            LogLeaseLost(logger, claim.OperationId);
            return false;
        }

        operation.RenewLease(timeProvider.GetUtcNow(), LeaseDuration());
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task CompleteAsync(OperationClaim claim, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockedId = await db.Database.SqlQueryRaw<Guid>(
            """
            SELECT o.id AS "Value"
            FROM provisioning_operations AS o
            WHERE o.id = {0}
            FOR UPDATE
            """,
            claim.OperationId).SingleOrDefaultAsync(cancellationToken);
        if (lockedId == Guid.Empty)
        {
            return;
        }

        var operation = await db.ProvisioningOperations
            .SingleAsync(o => o.Id == claim.OperationId, cancellationToken);
        if (operation.Status != OperationStatus.Running || operation.AttemptCount != claim.AttemptCount)
        {
            LogLeaseLost(logger, claim.OperationId);
            return;
        }

        var environment = await db.Environments
            .SingleAsync(e => e.Id == operation.EnvironmentId, cancellationToken);
        var now = timeProvider.GetUtcNow();

        if (operation.Kind == OperationKind.Delete)
        {
            if (environment.Status == EnvironmentStatus.Deleting)
            {
                environment.MarkDeleted(now);
                db.ActivityLogs.Add(new ActivityLog(
                    environment.Id,
                    environment.Name,
                    ActivityType.CleanupSucceeded,
                    ActivitySeverity.Info,
                    $"Environment '{environment.Name}' deleted and Kubernetes namespace cleaned up.",
                    JsonSerializer.Serialize(new
                    {
                        environmentId = environment.Id,
                        operationId = operation.Id
                    }),
                    now));
            }
        }
        else
        {
            if (environment.Status == EnvironmentStatus.Provisioning)
            {
                environment.MarkReady(now);
            }

            var message = operation.Kind switch
            {
                OperationKind.Provision => $"Environment '{environment.Name}' provisioned successfully.",
                OperationKind.Redeploy => $"Environment '{environment.Name}' redeployed successfully.",
                OperationKind.Restart => $"Environment '{environment.Name}' restarted successfully.",
                _ => $"Environment '{environment.Name}' operation '{operation.Kind}' succeeded."
            };
            db.ActivityLogs.Add(new ActivityLog(
                environment.Id,
                environment.Name,
                ActivityType.ProvisioningSucceeded,
                ActivitySeverity.Info,
                message,
                JsonSerializer.Serialize(new
                {
                    environmentId = environment.Id,
                    operationId = operation.Id,
                    kind = operation.Kind.ToString(),
                    attempt = operation.AttemptCount
                }),
                now));
        }

        operation.Complete(now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogOperationSucceeded(logger, operation.Id, environment.Id);
    }

    private async Task FailAsync(OperationClaim claim, Exception exception, CancellationToken cancellationToken)
    {
        var (category, rawMessage) = DescribeFailure(exception);
        var message = Truncate(rawMessage, MaxErrorLength);
        var retryable = IsRetryable(exception, category);

        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockedId = await db.Database.SqlQueryRaw<Guid>(
            """
            SELECT o.id AS "Value"
            FROM provisioning_operations AS o
            WHERE o.id = {0}
            FOR UPDATE
            """,
            claim.OperationId).SingleOrDefaultAsync(cancellationToken);
        if (lockedId == Guid.Empty)
        {
            return;
        }

        var operation = await db.ProvisioningOperations
            .SingleAsync(o => o.Id == claim.OperationId, cancellationToken);
        if (operation.Status != OperationStatus.Running || operation.AttemptCount != claim.AttemptCount)
        {
            LogLeaseLost(logger, claim.OperationId);
            return;
        }

        var environment = await db.Environments
            .SingleAsync(e => e.Id == operation.EnvironmentId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var maxAttempts = Math.Max(1, Options.MaxOperationAttempts);
        var shouldRetry = retryable && operation.AttemptCount < maxAttempts;
        var retryDelay = shouldRetry ? CalculateRetryDelay(operation.AttemptCount) : (TimeSpan?)null;

        operation.Fail(category, message, now, retryable: shouldRetry, retryDelay: retryDelay);

        if (shouldRetry)
        {
            if (operation.Kind == OperationKind.Delete && environment.Status == EnvironmentStatus.Deleting)
            {
                environment.RecordCleanupFailure(category, message, now);
            }

            LogOperationRetryScheduled(
                logger,
                operation.Id,
                operation.AttemptCount,
                (retryDelay ?? TimeSpan.Zero).TotalSeconds);
        }
        else
        {
            ApplyTerminalFailure(environment, operation, category, message, now);
            LogOperationFailed(logger, operation.Id, environment.Id);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private void ApplyTerminalFailure(
        EnvironmentEntity environment,
        ProvisioningOperation operation,
        ErrorCategory category,
        string error,
        DateTimeOffset at)
    {
        var truncatedError = Truncate(error, MaxErrorLength);
        if (operation.Kind == OperationKind.Delete)
        {
            if (environment.Status == EnvironmentStatus.Deleting)
            {
                environment.RecordCleanupFailure(category, truncatedError, at);
            }

            db.ActivityLogs.Add(new ActivityLog(
                environment.Id,
                environment.Name,
                ActivityType.CleanupFailed,
                ActivitySeverity.Error,
                Truncate(
                    $"Cleanup failed for environment '{environment.Name}': {truncatedError}",
                    MaxActivityMessageLength),
                JsonSerializer.Serialize(new
                {
                    environmentId = environment.Id,
                    operationId = operation.Id,
                    category = category.ToString()
                }),
                at));
            return;
        }

        if (environment.Status == EnvironmentStatus.Provisioning)
        {
            environment.MarkFailed(category, truncatedError, at);
        }
        else if (EnvironmentLifecycle.CanTransition(environment.Status, EnvironmentStatus.Failed))
        {
            if (environment.Status == EnvironmentStatus.Pending)
            {
                environment.MarkProvisioning(at);
            }

            environment.MarkFailed(category, truncatedError, at);
        }

        db.ActivityLogs.Add(new ActivityLog(
            environment.Id,
            environment.Name,
            ActivityType.ProvisioningFailed,
            ActivitySeverity.Error,
            Truncate(
                $"Provisioning failed for environment '{environment.Name}': {truncatedError}",
                MaxActivityMessageLength),
            JsonSerializer.Serialize(new
            {
                environmentId = environment.Id,
                operationId = operation.Id,
                category = category.ToString()
            }),
            at));
    }

    private static string? PrepareEnvironment(EnvironmentEntity environment, OperationKind kind, DateTimeOffset at)
    {
        switch (kind)
        {
            case OperationKind.Provision:
                if (environment.Status == EnvironmentStatus.Pending)
                {
                    environment.MarkProvisioning(at);
                    return null;
                }

                return environment.Status == EnvironmentStatus.Provisioning
                    ? null
                    : $"Environment '{environment.Name}' cannot be provisioned while in status '{environment.Status}'.";
            case OperationKind.Redeploy:
            case OperationKind.Restart:
                if (environment.Status is EnvironmentStatus.Ready or EnvironmentStatus.Failed)
                {
                    environment.MarkProvisioning(at);
                    return null;
                }

                return environment.Status == EnvironmentStatus.Provisioning
                    ? null
                    : $"Environment '{environment.Name}' cannot run '{kind}' while in status '{environment.Status}'.";
            case OperationKind.Delete:
                if (environment.Status == EnvironmentStatus.Deleting)
                {
                    return null;
                }

                if (EnvironmentLifecycle.CanTransition(environment.Status, EnvironmentStatus.Deleting))
                {
                    environment.RequestDeletion(at);
                    return null;
                }

                return $"Environment '{environment.Name}' cannot be deleted while in status '{environment.Status}'.";
            default:
                return $"Unsupported operation kind '{kind}'.";
        }
    }

    private static bool IsReady(
        EnvironmentResourcesDto resources,
        int expectedReplicas,
        string expectedImage)
    {
        if (!string.Equals(resources.NamespacePhase, "Active", StringComparison.Ordinal))
        {
            return false;
        }

        var deployment = resources.Deployments.FirstOrDefault(deployment =>
            string.Equals(deployment.Name, KubernetesResourceFactory.DeploymentName, StringComparison.Ordinal));
        if (deployment is null ||
            deployment.DesiredReplicas != expectedReplicas ||
            deployment.ReadyReplicas < expectedReplicas ||
            deployment.AvailableReplicas < expectedReplicas ||
            deployment.UpdatedReplicas < expectedReplicas ||
            deployment.ObservedGeneration < deployment.Generation)
        {
            return false;
        }

        if (!resources.Services.Any(service =>
                string.Equals(service.Name, KubernetesResourceFactory.ServiceName, StringComparison.Ordinal)) ||
            !resources.Ingresses.Any(ingress =>
                string.Equals(ingress.Name, KubernetesResourceFactory.IngressName, StringComparison.Ordinal)))
        {
            return false;
        }

        var readyPods = resources.Pods.Count(pod =>
            pod.Ready &&
            string.Equals(pod.Phase, "Running", StringComparison.Ordinal) &&
            string.Equals(pod.Image, expectedImage, StringComparison.Ordinal));
        return readyPods >= expectedReplicas;
    }

    private static (ErrorCategory Category, string Message) DescribeFailure(Exception exception)
    {
        var (category, rawMessage) = exception switch
        {
            KubernetesGatewayException gatewayException => (gatewayException.Category, gatewayException.Message),
            OperationCanceledException => (
                ErrorCategory.KubernetesApiUnavailable,
                "Operation was canceled before completion."),
            _ => (ErrorCategory.Unknown, FormattableString.Invariant($"Operation failed: {exception.Message}"))
        };

        return string.IsNullOrWhiteSpace(rawMessage)
            ? (category, "Operation failed.")
            : (category, rawMessage);
    }

    private static bool IsRetryable(Exception exception, ErrorCategory category)
    {
        if (exception is KubernetesNotConfiguredException or KubernetesOwnershipException)
        {
            return false;
        }

        return category is ErrorCategory.KubernetesApiUnavailable or ErrorCategory.CleanupFailed;
    }

    private TimeSpan LeaseDuration()
    {
        return Positive(Options.LeaseDuration, TimeSpan.FromMinutes(2));
    }

    private TimeSpan CalculateRetryDelay(int attemptCount)
    {
        var baseDelay = Options.RetryBaseDelay;
        if (baseDelay <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var maxDelay = Options.RetryMaxDelay > baseDelay ? Options.RetryMaxDelay : baseDelay;
        var factor = Math.Pow(2, Math.Clamp(attemptCount - 1, 0, 20));
        var seconds = Math.Min(maxDelay.TotalSeconds, baseDelay.TotalSeconds * factor);
        return TimeSpan.FromSeconds(seconds);
    }

    private static TimeSpan Positive(TimeSpan value, TimeSpan fallback)
    {
        return value > TimeSpan.Zero ? value : fallback;
    }

    private static string Truncate(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private sealed record OperationClaim(
        Guid OperationId,
        Guid EnvironmentId,
        OperationKind Kind,
        int AttemptCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Claimed operation {OperationId} for environment {EnvironmentId} (attempt {AttemptCount}).")]
    private static partial void LogOperationClaimed(
        ILogger logger,
        Guid operationId,
        Guid environmentId,
        int attemptCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reclaimed stale lease for operation {OperationId} after attempt {AttemptCount}.")]
    private static partial void LogStaleLeaseReclaimed(ILogger logger, Guid operationId, int attemptCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {OperationId} lease was lost before completion.")]
    private static partial void LogLeaseLost(ILogger logger, Guid operationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {OperationId} attempt {AttemptCount} failed and will retry after {RetryDelaySeconds} seconds.")]
    private static partial void LogOperationRetryScheduled(
        ILogger logger,
        Guid operationId,
        int attemptCount,
        double retryDelaySeconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "Operation {OperationId} for environment {EnvironmentId} failed permanently.")]
    private static partial void LogOperationFailed(ILogger logger, Guid operationId, Guid environmentId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Operation {OperationId} for environment {EnvironmentId} completed successfully.")]
    private static partial void LogOperationSucceeded(ILogger logger, Guid operationId, Guid environmentId);
}
