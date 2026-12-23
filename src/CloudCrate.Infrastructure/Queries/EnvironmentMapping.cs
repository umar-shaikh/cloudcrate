using CloudCrate.Application.Contracts;
using CloudCrate.Application.Naming;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CloudCrate.Infrastructure.Queries;

internal static class EnvironmentMapping
{
    internal static async Task<IReadOnlyList<EnvironmentSummaryDto>> MapSummariesAsync(
        CloudCrateDbContext db,
        IReadOnlyList<EnvironmentEntity> environments,
        EnvironmentUrlOptions urlOptions,
        CancellationToken cancellationToken)
    {
        if (environments.Count == 0)
        {
            return Array.Empty<EnvironmentSummaryDto>();
        }

        var applicationIds = environments.Select(e => e.ApplicationId).Distinct().ToArray();
        var versionIds = environments.Select(e => e.ApplicationVersionId).Distinct().ToArray();

        var applications = await db.Applications
            .AsNoTracking()
            .Where(a => applicationIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, StringComparer.Ordinal, cancellationToken);

        var versions = await db.ApplicationVersions
            .AsNoTracking()
            .Where(v => versionIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, cancellationToken);

        return environments
            .Select(e => ToSummary(
                e,
                applications.GetValueOrDefault(e.ApplicationId),
                versions.GetValueOrDefault(e.ApplicationVersionId),
                urlOptions))
            .ToList();
    }

    internal static EnvironmentSummaryDto ToSummary(
        EnvironmentEntity environment,
        ApplicationEntity? application,
        ApplicationVersion? version,
        EnvironmentUrlOptions urlOptions)
    {
        return new EnvironmentSummaryDto(
            environment.Id,
            environment.Name,
            environment.Status,
            environment.Namespace,
            environment.ApplicationId,
            application?.Name ?? environment.ApplicationId,
            version?.Version ?? "unknown",
            environment.Description,
            EnvironmentUrlBuilder.Build(environment.Namespace, urlOptions.Scheme, urlOptions.BaseDomain, urlOptions.Port),
            environment.CreatedAt,
            environment.UpdatedAt,
            environment.ExpiresAt,
            environment.ReadyAt,
            environment.DeletionRequestedAt,
            environment.DeletedAt,
            environment.LastError,
            environment.LastErrorCategory);
    }

    internal static EnvironmentDetailDto ToDetail(
        EnvironmentEntity environment,
        ApplicationEntity? application,
        ApplicationVersion? version,
        EnvironmentUrlOptions urlOptions,
        ProvisioningOperation? activeOperation)
    {
        return new EnvironmentDetailDto(
            environment.Id,
            environment.Name,
            environment.Status,
            environment.Namespace,
            environment.ApplicationId,
            application?.Name ?? environment.ApplicationId,
            version?.Version ?? "unknown",
            environment.Description,
            EnvironmentUrlBuilder.Build(environment.Namespace, urlOptions.Scheme, urlOptions.BaseDomain, urlOptions.Port),
            environment.CreatedAt,
            environment.UpdatedAt,
            environment.ExpiresAt,
            environment.ReadyAt,
            environment.DeletionRequestedAt,
            environment.DeletedAt,
            environment.LastError,
            environment.LastErrorCategory,
            activeOperation is null
                ? null
                : new OperationReferenceDto(
                    activeOperation.Id,
                    activeOperation.Kind,
                    activeOperation.Status,
                    activeOperation.AttemptCount,
                    activeOperation.CreatedAt,
                    activeOperation.LastError));
    }

    internal static ActivityDto ToActivityDto(ActivityLog activity)
    {
        return new ActivityDto(
            activity.Id,
            activity.EnvironmentId,
            activity.EnvironmentName,
            activity.Type,
            activity.Severity,
            activity.Message,
            activity.DetailsJson,
            activity.CreatedAt);
    }
}
