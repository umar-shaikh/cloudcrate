using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Queries;

public sealed class DashboardQueryService(
    CloudCrateDbContext db,
    IOptions<EnvironmentUrlOptions> urlOptions,
    TimeProvider timeProvider) : IDashboardQueryService
{
    public async Task<DashboardDto> GetAsync(CancellationToken cancellationToken)
    {
        var groupedCounts = await db.Environments
            .AsNoTracking()
            .GroupBy(e => e.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var distribution = Enum.GetValues<EnvironmentStatus>()
            .Select(status => new StatusCountDto(
                status,
                groupedCounts.FirstOrDefault(group => group.Status == status)?.Count ?? 0))
            .ToList();

        int CountFor(EnvironmentStatus status) =>
            groupedCounts.FirstOrDefault(group => group.Status == status)?.Count ?? 0;

        var total = groupedCounts.Sum(group => group.Count);
        var cutoff = timeProvider.GetUtcNow().AddHours(-24);

        var recentlyTerminatedQuery = db.Environments
            .AsNoTracking()
            .Where(e =>
                (e.Status == EnvironmentStatus.Deleted && e.DeletedAt != null && e.DeletedAt >= cutoff) ||
                (e.Status == EnvironmentStatus.Expired && e.UpdatedAt >= cutoff));

        var recentlyTerminatedCount = await recentlyTerminatedQuery.CountAsync(cancellationToken);
        var recentlyTerminatedRows = await recentlyTerminatedQuery
            .OrderByDescending(e => e.UpdatedAt)
            .Take(5)
            .ToListAsync(cancellationToken);

        var recentlyTerminated = await EnvironmentMapping.MapSummariesAsync(
            db,
            recentlyTerminatedRows,
            urlOptions.Value,
            cancellationToken);

        var cleanupFailures = await db.Environments
            .AsNoTracking()
            .CountAsync(e => e.Status == EnvironmentStatus.Deleting && e.LastError != null, cancellationToken);

        var recentActivityRows = await db.ActivityLogs
            .AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(10)
            .ToListAsync(cancellationToken);

        var recentActivity = recentActivityRows.Select(EnvironmentMapping.ToActivityDto).ToList();

        return new DashboardDto(
            total,
            CountFor(EnvironmentStatus.Ready),
            CountFor(EnvironmentStatus.Pending) + CountFor(EnvironmentStatus.Provisioning),
            CountFor(EnvironmentStatus.Failed),
            recentlyTerminatedCount,
            cleanupFailures,
            distribution,
            recentActivity,
            recentlyTerminated);
    }
}
