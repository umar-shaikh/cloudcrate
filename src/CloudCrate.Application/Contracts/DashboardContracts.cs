using CloudCrate.Domain.Enums;

namespace CloudCrate.Application.Contracts;

public sealed record StatusCountDto(EnvironmentStatus Status, int Count);

public sealed record DashboardDto(
    int TotalEnvironments,
    int ActiveEnvironments,
    int ProvisioningEnvironments,
    int FailedEnvironments,
    int RecentlyTerminatedEnvironments,
    int CleanupFailures,
    IReadOnlyList<StatusCountDto> StatusDistribution,
    IReadOnlyList<ActivityDto> RecentActivity,
    IReadOnlyList<EnvironmentSummaryDto> RecentlyTerminated);
