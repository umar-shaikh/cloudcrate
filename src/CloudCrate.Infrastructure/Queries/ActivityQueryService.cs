using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Queries;

public sealed class ActivityQueryService(
    CloudCrateDbContext db,
    IOptions<PlatformOptions> platformOptions) : IActivityQueryService
{
    public async Task<PagedResult<ActivityDto>> ListAsync(ActivityListQuery query, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, query.Page);
        var options = platformOptions.Value;
        var pageSize = query.PageSize <= 0
            ? options.DefaultPageSize
            : Math.Min(query.PageSize, options.MaxPageSize);

        IQueryable<ActivityLog> activities = db.ActivityLogs.AsNoTracking();

        if (query.Type is not null)
        {
            activities = activities.Where(a => a.Type == query.Type);
        }

        if (query.EnvironmentId is not null)
        {
            activities = activities.Where(a => a.EnvironmentId == query.EnvironmentId);
        }

        var totalCount = await activities.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<ActivityDto>(Array.Empty<ActivityDto>(), page, pageSize, 0);
        }

        var skip = (long)(page - 1) * pageSize;
        if (skip >= totalCount)
        {
            return new PagedResult<ActivityDto>(Array.Empty<ActivityDto>(), page, pageSize, totalCount);
        }

        var rows = await activities
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((int)skip)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = rows.Select(EnvironmentMapping.ToActivityDto).ToList();
        return new PagedResult<ActivityDto>(items, page, pageSize, totalCount);
    }
}
