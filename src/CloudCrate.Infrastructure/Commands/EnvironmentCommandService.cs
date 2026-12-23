using System.Text.Json;
using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Naming;
using CloudCrate.Application.Options;
using CloudCrate.Domain;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Persistence;
using CloudCrate.Infrastructure.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CloudCrate.Infrastructure.Commands;

public sealed class EnvironmentCommandService(
    CloudCrateDbContext db,
    IOptions<PlatformOptions> platformOptions,
    IOptions<EnvironmentUrlOptions> urlOptions,
    TimeProvider timeProvider) : IEnvironmentCommandService
{
    private const int MaxNamespaceAttempts = 10;
    private const int MaxDescriptionLength = 500;

    public async Task<CommandResult<EnvironmentOperationDto>> CreateAsync(
        CreateEnvironmentCommand command,
        CancellationToken cancellationToken)
    {
        var options = platformOptions.Value;
        var name = command.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Validation,
                "invalid_name",
                "Environment name is required.");
        }

        if (name.Length > options.MaxEnvironmentNameLength)
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Validation,
                "invalid_name",
                $"Environment name must be at most {options.MaxEnvironmentNameLength} characters.");
        }

        if (name.Any(char.IsControl))
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Validation,
                "invalid_name",
                "Environment name cannot contain control characters.");
        }

        var applicationId = command.ApplicationId?.Trim();
        if (string.IsNullOrWhiteSpace(applicationId))
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Validation,
                "invalid_application",
                "Application id is required.");
        }

        var description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim();
        if (description is not null && description.Length > MaxDescriptionLength)
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Validation,
                "invalid_description",
                $"Description must be at most {MaxDescriptionLength} characters.");
        }

        var maxLifetimeMinutes = checked(options.MaxLifetimeDays * 24 * 60);
        var lifetimeMinutes = command.LifetimeMinutes ?? options.DefaultLifetimeMinutes;
        if (lifetimeMinutes < options.MinLifetimeMinutes || lifetimeMinutes > maxLifetimeMinutes)
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Validation,
                "invalid_lifetime",
                $"Lifetime must be between {options.MinLifetimeMinutes} minutes and {options.MaxLifetimeDays} days.");
        }

        var nameInUse = await db.Environments
            .AnyAsync(e => e.Name == name && e.Status != EnvironmentStatus.Deleted, cancellationToken);
        if (nameInUse)
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Conflict,
                "environment_name_conflict",
                $"An active environment named '{name}' already exists.");
        }

        var application = await db.Applications
            .AsNoTracking()
            .Include(a => a.Versions)
            .SingleOrDefaultAsync(a => a.Id == applicationId, cancellationToken);
        if (application is null)
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.NotFound,
                "application_not_found",
                $"Application '{applicationId}' was not found.");
        }

        var requestedVersion = command.Version?.Trim();
        var version = string.IsNullOrWhiteSpace(requestedVersion)
            ? application.Versions.SingleOrDefault(v => v.IsDefault)
            : application.Versions.SingleOrDefault(v =>
                string.Equals(v.Version, requestedVersion, StringComparison.Ordinal));
        if (version is null)
        {
            return string.IsNullOrWhiteSpace(requestedVersion)
                ? CommandResult.Failure<EnvironmentOperationDto>(
                    CommandErrorType.NotFound,
                    "default_version_not_available",
                    $"Application '{applicationId}' has no default version.")
                : CommandResult.Failure<EnvironmentOperationDto>(
                    CommandErrorType.NotFound,
                    "application_version_not_found",
                    $"Application '{applicationId}' does not have version '{requestedVersion}'.");
        }

        var namespaceName = await AllocateNamespaceAsync(name, cancellationToken);
        if (namespaceName is null)
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Conflict,
                "namespace_unavailable",
                "Could not allocate a unique Kubernetes namespace name.");
        }

        var now = timeProvider.GetUtcNow();
        var environment = new EnvironmentEntity(
            Guid.NewGuid(),
            name,
            namespaceName,
            application.Id,
            version.Id,
            description,
            now,
            now.AddMinutes(lifetimeMinutes));
        var operation = new ProvisioningOperation(Guid.NewGuid(), environment.Id, OperationKind.Provision, now);
        var activity = new ActivityLog(
            environment.Id,
            environment.Name,
            ActivityType.Created,
            ActivitySeverity.Info,
            $"Environment '{environment.Name}' created for {application.Name} {version.Version}.",
            JsonSerializer.Serialize(new
            {
                environmentId = environment.Id,
                operationId = operation.Id,
                applicationId = application.Id,
                version = version.Version
            }),
            now);

        db.Environments.Add(environment);
        return await SaveOperationAsync(environment, operation, activity, application, version, cancellationToken);
    }

    public async Task<CommandResult<EnvironmentOperationDto>> RequestDeletionAsync(
        Guid environmentId,
        CancellationToken cancellationToken)
    {
        var environment = await db.Environments
            .SingleOrDefaultAsync(e => e.Id == environmentId, cancellationToken);
        if (environment is null)
        {
            return EnvironmentNotFound<EnvironmentOperationDto>(environmentId);
        }

        if (environment.Status is EnvironmentStatus.Deleting or EnvironmentStatus.Deleted ||
            !EnvironmentLifecycle.CanTransition(environment.Status, EnvironmentStatus.Deleting))
        {
            return InvalidEnvironmentState<EnvironmentOperationDto>(environment, "deleted");
        }

        if (await HasActiveOperationAsync(environmentId, cancellationToken))
        {
            return OperationConflict<EnvironmentOperationDto>();
        }

        var now = timeProvider.GetUtcNow();
        environment.RequestDeletion(now);
        var operation = new ProvisioningOperation(Guid.NewGuid(), environmentId, OperationKind.Delete, now);
        var activity = new ActivityLog(
            environmentId,
            environment.Name,
            ActivityType.ManualDelete,
            ActivitySeverity.Info,
            $"Deletion requested for environment '{environment.Name}'.",
            JsonSerializer.Serialize(new { environmentId, operationId = operation.Id }),
            now);

        var (application, version) = await LoadCatalogAsync(environment, cancellationToken);
        return await SaveOperationAsync(environment, operation, activity, application, version, cancellationToken);
    }

    public async Task<CommandResult<EnvironmentOperationDto>> RestartAsync(
        Guid environmentId,
        CancellationToken cancellationToken)
    {
        var environment = await db.Environments
            .SingleOrDefaultAsync(e => e.Id == environmentId, cancellationToken);
        if (environment is null)
        {
            return EnvironmentNotFound<EnvironmentOperationDto>(environmentId);
        }

        if (environment.Status is not (EnvironmentStatus.Ready or EnvironmentStatus.Failed))
        {
            return InvalidEnvironmentState<EnvironmentOperationDto>(environment, "restarted");
        }

        if (await HasActiveOperationAsync(environmentId, cancellationToken))
        {
            return OperationConflict<EnvironmentOperationDto>();
        }

        var now = timeProvider.GetUtcNow();
        var operation = new ProvisioningOperation(Guid.NewGuid(), environmentId, OperationKind.Restart, now);
        var activity = new ActivityLog(
            environmentId,
            environment.Name,
            ActivityType.Restarted,
            ActivitySeverity.Info,
            $"Restart requested for environment '{environment.Name}'.",
            JsonSerializer.Serialize(new { environmentId, operationId = operation.Id }),
            now);

        var (application, version) = await LoadCatalogAsync(environment, cancellationToken);
        return await SaveOperationAsync(environment, operation, activity, application, version, cancellationToken);
    }

    public async Task<CommandResult<EnvironmentOperationDto>> RedeployAsync(
        Guid environmentId,
        string? version,
        CancellationToken cancellationToken)
    {
        var environment = await db.Environments
            .SingleOrDefaultAsync(e => e.Id == environmentId, cancellationToken);
        if (environment is null)
        {
            return EnvironmentNotFound<EnvironmentOperationDto>(environmentId);
        }

        if (environment.Status is not (EnvironmentStatus.Ready or EnvironmentStatus.Failed))
        {
            return InvalidEnvironmentState<EnvironmentOperationDto>(environment, "redeployed");
        }

        if (await HasActiveOperationAsync(environmentId, cancellationToken))
        {
            return OperationConflict<EnvironmentOperationDto>();
        }

        var application = await db.Applications
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == environment.ApplicationId, cancellationToken);
        var currentVersion = await db.ApplicationVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == environment.ApplicationVersionId, cancellationToken);
        if (application is null || currentVersion is null)
        {
            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.NotFound,
                "application_version_not_found",
                "The environment's application version is no longer available.");
        }

        var requestedVersion = version?.Trim();
        var targetVersion = currentVersion;
        if (!string.IsNullOrWhiteSpace(requestedVersion))
        {
            targetVersion = await db.ApplicationVersions
                .AsNoTracking()
                .SingleOrDefaultAsync(v =>
                    v.ApplicationId == environment.ApplicationId &&
                    v.Version == requestedVersion,
                    cancellationToken);
            if (targetVersion is null)
            {
                return CommandResult.Failure<EnvironmentOperationDto>(
                    CommandErrorType.NotFound,
                    "application_version_not_found",
                    $"Application '{environment.ApplicationId}' does not have version '{requestedVersion}'.");
            }
        }

        var now = timeProvider.GetUtcNow();
        var previousVersion = currentVersion.Version;
        if (targetVersion.Id != environment.ApplicationVersionId)
        {
            environment.ChangeApplicationVersion(targetVersion.Id, now);
        }

        var operation = new ProvisioningOperation(Guid.NewGuid(), environmentId, OperationKind.Redeploy, now);
        var activity = new ActivityLog(
            environmentId,
            environment.Name,
            ActivityType.Redeployed,
            ActivitySeverity.Info,
            $"Redeployment of environment '{environment.Name}' to version '{targetVersion.Version}' requested.",
            JsonSerializer.Serialize(new
            {
                environmentId,
                operationId = operation.Id,
                fromVersion = previousVersion,
                toVersion = targetVersion.Version
            }),
            now);

        return await SaveOperationAsync(environment, operation, activity, application, targetVersion, cancellationToken);
    }

    public async Task<CommandResult<EnvironmentDetailDto>> ExtendAsync(
        Guid environmentId,
        int additionalMinutes,
        CancellationToken cancellationToken)
    {
        if (additionalMinutes <= 0)
        {
            return CommandResult.Failure<EnvironmentDetailDto>(
                CommandErrorType.Validation,
                "invalid_additional_minutes",
                "Additional minutes must be greater than zero.");
        }

        var environment = await db.Environments
            .SingleOrDefaultAsync(e => e.Id == environmentId, cancellationToken);
        if (environment is null)
        {
            return EnvironmentNotFound<EnvironmentDetailDto>(environmentId);
        }

        if (environment.Status is not (EnvironmentStatus.Ready or EnvironmentStatus.Failed))
        {
            return InvalidEnvironmentState<EnvironmentDetailDto>(environment, "extended");
        }

        var now = timeProvider.GetUtcNow();
        var maxExpiry = environment.CreatedAt.AddDays(platformOptions.Value.MaxLifetimeDays);
        var baseTime = environment.ExpiresAt > now ? environment.ExpiresAt : now;
        var maxAdditionalMinutes = (maxExpiry - baseTime).TotalMinutes;
        if (maxAdditionalMinutes <= 0 || additionalMinutes > maxAdditionalMinutes)
        {
            return CommandResult.Failure<EnvironmentDetailDto>(
                CommandErrorType.Validation,
                "lifetime_limit_exceeded",
                $"Environment lifetime cannot exceed {platformOptions.Value.MaxLifetimeDays} days from creation.");
        }

        var previousExpiresAt = environment.ExpiresAt;
        var newExpiresAt = baseTime.AddMinutes(additionalMinutes);
        environment.Extend(newExpiresAt, now);

        db.ActivityLogs.Add(new ActivityLog(
            environmentId,
            environment.Name,
            ActivityType.Extended,
            ActivitySeverity.Info,
            $"Expiration extended by {additionalMinutes} minutes.",
            JsonSerializer.Serialize(new
            {
                environmentId,
                previousExpiresAt,
                newExpiresAt
            }),
            now));

        await db.SaveChangesAsync(cancellationToken);

        var (application, version) = await LoadCatalogAsync(environment, cancellationToken);
        var activeOperation = await db.ProvisioningOperations
            .AsNoTracking()
            .Where(o => o.EnvironmentId == environmentId &&
                        (o.Status == OperationStatus.Pending || o.Status == OperationStatus.Running))
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var detail = EnvironmentMapping.ToDetail(
            environment,
            application,
            version,
            urlOptions.Value,
            activeOperation);
        return CommandResult.Success(detail);
    }

    private async Task<CommandResult<EnvironmentOperationDto>> SaveOperationAsync(
        EnvironmentEntity environment,
        ProvisioningOperation operation,
        ActivityLog activity,
        ApplicationEntity? application,
        ApplicationVersion? version,
        CancellationToken cancellationToken)
    {
        db.ProvisioningOperations.Add(operation);
        db.ActivityLogs.Add(activity);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception, out var constraint))
        {
            if (constraint?.Contains("provisioning_operations", StringComparison.OrdinalIgnoreCase) == true)
            {
                return OperationConflict<EnvironmentOperationDto>();
            }

            if (constraint?.Contains("name", StringComparison.OrdinalIgnoreCase) == true)
            {
                return CommandResult.Failure<EnvironmentOperationDto>(
                    CommandErrorType.Conflict,
                    "environment_name_conflict",
                    $"An active environment named '{environment.Name}' already exists.");
            }

            if (constraint?.Contains("namespace", StringComparison.OrdinalIgnoreCase) == true)
            {
                return CommandResult.Failure<EnvironmentOperationDto>(
                    CommandErrorType.Conflict,
                    "namespace_conflict",
                    "The allocated Kubernetes namespace is already in use.");
            }

            return CommandResult.Failure<EnvironmentOperationDto>(
                CommandErrorType.Conflict,
                "conflict",
                "The request conflicted with another change. Please retry.");
        }

        var summary = EnvironmentMapping.ToSummary(environment, application, version, urlOptions.Value);
        return CommandResult.Success(
            new EnvironmentOperationDto(summary, ToOperationReference(operation)));
    }

    private async Task<string?> AllocateNamespaceAsync(string environmentName, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxNamespaceAttempts; attempt++)
        {
            var candidate = NamespaceNameGenerator.Generate(
                environmentName,
                NamespaceNameGenerator.GenerateSuffix());
            var exists = await db.Environments.AnyAsync(e => e.Namespace == candidate, cancellationToken);
            if (!exists)
            {
                return candidate;
            }
        }

        return null;
    }

    private async Task<bool> HasActiveOperationAsync(Guid environmentId, CancellationToken cancellationToken)
    {
        return await db.ProvisioningOperations.AnyAsync(
            o => o.EnvironmentId == environmentId &&
                 (o.Status == OperationStatus.Pending || o.Status == OperationStatus.Running),
            cancellationToken);
    }

    private async Task<(ApplicationEntity? Application, ApplicationVersion? Version)> LoadCatalogAsync(
        EnvironmentEntity environment,
        CancellationToken cancellationToken)
    {
        var application = await db.Applications
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == environment.ApplicationId, cancellationToken);
        var version = await db.ApplicationVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == environment.ApplicationVersionId, cancellationToken);
        return (application, version);
    }

    private static OperationReferenceDto ToOperationReference(ProvisioningOperation operation)
    {
        return new OperationReferenceDto(
            operation.Id,
            operation.Kind,
            operation.Status,
            operation.AttemptCount,
            operation.CreatedAt,
            operation.LastError);
    }

    private static bool IsUniqueViolation(DbUpdateException exception, out string? constraint)
    {
        if (exception.InnerException is PostgresException { SqlState: "23505" } postgresException)
        {
            constraint = postgresException.ConstraintName;
            return true;
        }

        constraint = null;
        return false;
    }

    private static CommandResult<T> EnvironmentNotFound<T>(Guid environmentId)
    {
        return CommandResult.Failure<T>(
            CommandErrorType.NotFound,
            "environment_not_found",
            $"Environment '{environmentId}' was not found.");
    }

    private static CommandResult<T> InvalidEnvironmentState<T>(EnvironmentEntity environment, string action)
    {
        return CommandResult.Failure<T>(
            CommandErrorType.InvalidState,
            "invalid_environment_state",
            $"Environment '{environment.Name}' cannot be {action} while in status '{environment.Status}'.");
    }

    private static CommandResult<T> OperationConflict<T>()
    {
        return CommandResult.Failure<T>(
            CommandErrorType.Conflict,
            "operation_in_progress",
            "An operation is already in progress for this environment.");
    }
}
