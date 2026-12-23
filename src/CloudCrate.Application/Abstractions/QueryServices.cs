using CloudCrate.Application.Contracts;
using CloudCrate.Domain.Enums;

namespace CloudCrate.Application.Abstractions;

public interface IEnvironmentQueryService
{
    Task<PagedResult<EnvironmentSummaryDto>> ListAsync(EnvironmentListQuery query, CancellationToken cancellationToken);

    Task<EnvironmentDetailDto?> GetAsync(Guid id, CancellationToken cancellationToken);
}

public interface IApplicationCatalogQueryService
{
    Task<IReadOnlyList<ApplicationDto>> ListAsync(CancellationToken cancellationToken);

    Task<ApplicationDto?> GetAsync(string id, CancellationToken cancellationToken);
}

public interface IActivityQueryService
{
    Task<PagedResult<ActivityDto>> ListAsync(ActivityListQuery query, CancellationToken cancellationToken);
}

public interface IDashboardQueryService
{
    Task<DashboardDto> GetAsync(CancellationToken cancellationToken);
}

public sealed record DatabaseHealth(bool Available, long? LatencyMs, string? Error);

public interface IDatabaseHealthProbe
{
    Task<DatabaseHealth> CheckAsync(CancellationToken cancellationToken);
}
