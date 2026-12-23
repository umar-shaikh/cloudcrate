using System.Text.Json;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Processing;

public sealed partial class ExpirationProcessor(
    CloudCrateDbContext db,
    IOptions<WorkerOptions> workerOptions,
    TimeProvider timeProvider,
    ILogger<ExpirationProcessor> logger)
{
    public async Task<int> ExpireDueAsync(CancellationToken cancellationToken)
    {
        var batchSize = Math.Clamp(workerOptions.Value.ExpirationBatchSize, 1, 500);
        var now = timeProvider.GetUtcNow();
        var dueIds = await db.Environments
            .AsNoTracking()
            .Where(e =>
                e.ExpiresAt <= now &&
                (e.Status == EnvironmentStatus.Ready ||
                 e.Status == EnvironmentStatus.Failed ||
                 e.Status == EnvironmentStatus.Expired) &&
                !db.ProvisioningOperations.Any(o =>
                    o.EnvironmentId == e.Id &&
                    (o.Status == OperationStatus.Pending || o.Status == OperationStatus.Running)))
            .OrderBy(e => e.ExpiresAt)
            .ThenBy(e => e.Id)
            .Select(e => e.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var environmentId in dueIds)
        {
            if (await ExpireOneAsync(environmentId, cancellationToken))
            {
                expired++;
            }
        }

        return expired;
    }

    private async Task<bool> ExpireOneAsync(Guid environmentId, CancellationToken cancellationToken)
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
            environmentId).SingleOrDefaultAsync(cancellationToken);
        if (lockedId == Guid.Empty)
        {
            return false;
        }

        var environment = await db.Environments
            .SingleAsync(e => e.Id == environmentId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (environment.ExpiresAt > now ||
            environment.Status is not (EnvironmentStatus.Ready or EnvironmentStatus.Failed or EnvironmentStatus.Expired))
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

        if (environment.Status != EnvironmentStatus.Expired)
        {
            environment.MarkExpired(now);
        }

        var operation = new ProvisioningOperation(Guid.NewGuid(), environment.Id, OperationKind.Delete, now);
        db.ProvisioningOperations.Add(operation);
        db.ActivityLogs.Add(new ActivityLog(
            environment.Id,
            environment.Name,
            ActivityType.Expired,
            ActivitySeverity.Info,
            $"Environment '{environment.Name}' expired and cleanup was queued.",
            JsonSerializer.Serialize(new
            {
                environmentId = environment.Id,
                operationId = operation.Id,
                expiresAt = environment.ExpiresAt
            }),
            now));

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogEnvironmentExpired(logger, environment.Id, operation.Id);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Environment {EnvironmentId} expired; queued delete operation {OperationId}.")]
    private static partial void LogEnvironmentExpired(ILogger logger, Guid environmentId, Guid operationId);
}
