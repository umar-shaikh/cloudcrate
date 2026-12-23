using System.Text.Json;
using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Kubernetes;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Processing;

public sealed partial class ReconciliationProcessor(
    CloudCrateDbContext db,
    IKubernetesGateway gateway,
    IOptions<WorkerOptions> workerOptions,
    TimeProvider timeProvider,
    ILogger<ReconciliationProcessor> logger)
{
    private const int MaxErrorLength = 2000;
    private const int MaxActivityMessageLength = 1000;

    public async Task<int> ReconcileAsync(CancellationToken cancellationToken)
    {
        var batchSize = Math.Clamp(workerOptions.Value.ReconciliationBatchSize, 1, 500);
        var afterId = Guid.Empty;
        var markedUnhealthy = 0;

        while (true)
        {
            var candidateIds = await db.Environments
                .FromSqlRaw(
                    """
                    SELECT e.*
                    FROM environments AS e
                    WHERE e.status = 'Ready'
                      AND e.id > {0}
                      AND NOT EXISTS (
                          SELECT 1
                          FROM provisioning_operations AS o
                          WHERE o.environment_id = e.id
                            AND o.status IN ('Pending', 'Running'))
                    ORDER BY e.id
                    LIMIT {1}
                    """,
                    afterId,
                    batchSize)
                .AsNoTracking()
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);

            if (candidateIds.Count == 0)
            {
                break;
            }

            foreach (var environmentId in candidateIds)
            {
                var environment = await db.Environments
                    .AsNoTracking()
                    .SingleOrDefaultAsync(e => e.Id == environmentId, cancellationToken);
                if (environment is null)
                {
                    continue;
                }

                var resources = await gateway.GetResourcesAsync(
                    new EnvironmentKubernetesTarget(environment.Id, environment.Name, environment.Namespace),
                    cancellationToken);
                if (!resources.ClusterReachable)
                {
                    LogClusterUnreachable(logger, environment.Id, resources.Error);
                    continue;
                }

                if (IsHealthy(resources))
                {
                    continue;
                }

                if (await MarkUnhealthyAsync(environment, resources, cancellationToken))
                {
                    markedUnhealthy++;
                }
            }

            afterId = candidateIds[^1];
            if (candidateIds.Count < batchSize)
            {
                break;
            }
        }

        return markedUnhealthy;
    }

    private async Task<bool> MarkUnhealthyAsync(
        EnvironmentEntity candidate,
        EnvironmentResourcesDto resources,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockedId = await db.Database.SqlQueryRaw<Guid>(
            """
            SELECT e.id AS "Value"
            FROM environments AS e
            WHERE e.id = {0}
            FOR UPDATE SKIP LOCKED
            """,
            candidate.Id).SingleOrDefaultAsync(cancellationToken);
        if (lockedId == Guid.Empty)
        {
            return false;
        }

        var environment = await db.Environments
            .SingleAsync(e => e.Id == candidate.Id, cancellationToken);
        if (environment.Status != EnvironmentStatus.Ready)
        {
            return false;
        }

        var hasActiveOperation = await db.ProvisioningOperations.AnyAsync(
            o => o.EnvironmentId == environment.Id &&
                 (o.Status == OperationStatus.Pending || o.Status == OperationStatus.Running),
            cancellationToken);
        if (hasActiveOperation)
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var error = Truncate(BuildUnhealthyMessage(resources), MaxErrorLength);
        environment.MarkFailed(ErrorCategory.ProvisioningFailed, error, now);
        db.ActivityLogs.Add(new ActivityLog(
            environment.Id,
            environment.Name,
            ActivityType.BecameUnhealthy,
            ActivitySeverity.Warning,
            Truncate($"Environment '{environment.Name}' became unhealthy: {error}", MaxActivityMessageLength),
            JsonSerializer.Serialize(new
            {
                environmentId = environment.Id,
                namespaceName = environment.Namespace,
                category = ErrorCategory.ProvisioningFailed.ToString()
            }),
            now));

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogEnvironmentUnhealthy(logger, environment.Id);
        return true;
    }

    private static bool IsHealthy(EnvironmentResourcesDto resources)
    {
        if (!string.Equals(resources.NamespacePhase, "Active", StringComparison.Ordinal))
        {
            return false;
        }

        var deployment = resources.Deployments.FirstOrDefault(deployment =>
            string.Equals(deployment.Name, KubernetesResourceFactory.DeploymentName, StringComparison.Ordinal));
        if (deployment is null ||
            deployment.DesiredReplicas <= 0 ||
            deployment.ReadyReplicas < deployment.DesiredReplicas ||
            deployment.AvailableReplicas < deployment.DesiredReplicas ||
            deployment.UpdatedReplicas < deployment.DesiredReplicas ||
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
            pod.Ready && string.Equals(pod.Phase, "Running", StringComparison.Ordinal));
        return readyPods >= deployment.DesiredReplicas;
    }

    private static string BuildUnhealthyMessage(EnvironmentResourcesDto resources)
    {
        var issues = new List<string>();
        if (!string.Equals(resources.NamespacePhase, "Active", StringComparison.Ordinal))
        {
            issues.Add(FormattableString.Invariant(
                $"namespace phase is '{resources.NamespacePhase ?? "Unknown"}'"));
        }

        var deployment = resources.Deployments.FirstOrDefault(deployment =>
            string.Equals(deployment.Name, KubernetesResourceFactory.DeploymentName, StringComparison.Ordinal));
        if (deployment is null)
        {
            issues.Add($"deployment '{KubernetesResourceFactory.DeploymentName}' is missing");
        }
        else if (deployment.DesiredReplicas <= 0 ||
                 deployment.ReadyReplicas < deployment.DesiredReplicas ||
                 deployment.AvailableReplicas < deployment.DesiredReplicas ||
                 deployment.UpdatedReplicas < deployment.DesiredReplicas ||
                 deployment.ObservedGeneration < deployment.Generation)
        {
            issues.Add(FormattableString.Invariant(
                $"deployment '{deployment.Name}' is not ready (ready {deployment.ReadyReplicas}/{deployment.DesiredReplicas}, available {deployment.AvailableReplicas}, updated {deployment.UpdatedReplicas})"));
        }

        if (!resources.Services.Any(service =>
                string.Equals(service.Name, KubernetesResourceFactory.ServiceName, StringComparison.Ordinal)))
        {
            issues.Add($"service '{KubernetesResourceFactory.ServiceName}' is missing");
        }

        if (!resources.Ingresses.Any(ingress =>
                string.Equals(ingress.Name, KubernetesResourceFactory.IngressName, StringComparison.Ordinal)))
        {
            issues.Add($"ingress '{KubernetesResourceFactory.IngressName}' is missing");
        }

        var desiredPods = deployment?.DesiredReplicas ?? 1;
        if (desiredPods <= 0)
        {
            desiredPods = 1;
        }

        var readyPods = resources.Pods.Count(pod =>
            pod.Ready && string.Equals(pod.Phase, "Running", StringComparison.Ordinal));
        if (readyPods < desiredPods)
        {
            issues.Add(FormattableString.Invariant($"ready pods {readyPods}/{desiredPods}"));
        }

        return issues.Count == 0
            ? "Kubernetes resources are unhealthy."
            : $"Kubernetes resources are unhealthy: {string.Join("; ", issues)}.";
    }

    private static string Truncate(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped reconciliation for environment {EnvironmentId} because the cluster is unreachable: {Error}")]
    private static partial void LogClusterUnreachable(ILogger logger, Guid environmentId, string? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciliation marked environment {EnvironmentId} as failed.")]
    private static partial void LogEnvironmentUnhealthy(ILogger logger, Guid environmentId);
}
