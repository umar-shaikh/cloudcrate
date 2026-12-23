using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Queries;

public sealed class EnvironmentQueryService(
    CloudCrateDbContext db,
    IOptions<EnvironmentUrlOptions> urlOptions,
    IOptions<PlatformOptions> platformOptions) : IEnvironmentQueryService
{
    public async Task<PagedResult<EnvironmentSummaryDto>> ListAsync(
        EnvironmentListQuery query,
        CancellationToken cancellationToken)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = NormalizePageSize(query.PageSize);

        IQueryable<EnvironmentEntity> environments = db.Environments.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var escaped = query.Search.Trim()
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);
            var pattern = $"%{escaped}%";

            environments = environments.Where(e =>
                EF.Functions.ILike(e.Name, pattern, "\\") ||
                EF.Functions.ILike(e.Namespace, pattern, "\\") ||
                EF.Functions.ILike(e.ApplicationId, pattern, "\\"));
        }

        if (query.Status is not null)
        {
            environments = environments.Where(e => e.Status == query.Status);
        }

        if (!string.IsNullOrWhiteSpace(query.ApplicationId))
        {
            var applicationId = query.ApplicationId.Trim();
            environments = environments.Where(e => e.ApplicationId == applicationId);
        }

        var totalCount = await environments.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<EnvironmentSummaryDto>(Array.Empty<EnvironmentSummaryDto>(), page, pageSize, 0);
        }

        var skip = (long)(page - 1) * pageSize;
        if (skip >= totalCount)
        {
            return new PagedResult<EnvironmentSummaryDto>(Array.Empty<EnvironmentSummaryDto>(), page, pageSize, totalCount);
        }

        var rows = await environments
            .OrderByDescending(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .Skip((int)skip)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = await EnvironmentMapping.MapSummariesAsync(db, rows, urlOptions.Value, cancellationToken);
        return new PagedResult<EnvironmentSummaryDto>(items, page, pageSize, totalCount);
    }

    public async Task<EnvironmentDetailDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var environment = await db.Environments
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

        if (environment is null)
        {
            return null;
        }

        var application = await db.Applications
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == environment.ApplicationId, cancellationToken);

        var version = await db.ApplicationVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == environment.ApplicationVersionId, cancellationToken);

        var activeOperation = await db.ProvisioningOperations
            .AsNoTracking()
            .Where(o => o.EnvironmentId == id &&
                        (o.Status == OperationStatus.Pending || o.Status == OperationStatus.Running))
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return EnvironmentMapping.ToDetail(
            environment,
            application,
            version,
            urlOptions.Value,
            activeOperation);
    }

    private int NormalizePageSize(int requestedPageSize)
    {
        var options = platformOptions.Value;
        if (requestedPageSize <= 0)
        {
            return options.DefaultPageSize;
        }

        return Math.Min(requestedPageSize, options.MaxPageSize);
    }
}
