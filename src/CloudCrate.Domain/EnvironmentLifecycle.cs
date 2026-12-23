using CloudCrate.Domain.Enums;

namespace CloudCrate.Domain;

public static class EnvironmentLifecycle
{
    private static readonly Dictionary<EnvironmentStatus, EnvironmentStatus[]> AllowedTransitions =
        new Dictionary<EnvironmentStatus, EnvironmentStatus[]>
        {
            [EnvironmentStatus.Pending] = [EnvironmentStatus.Provisioning, EnvironmentStatus.Deleting],
            [EnvironmentStatus.Provisioning] = [EnvironmentStatus.Ready, EnvironmentStatus.Failed, EnvironmentStatus.Deleting],
            [EnvironmentStatus.Ready] = [EnvironmentStatus.Provisioning, EnvironmentStatus.Failed, EnvironmentStatus.Deleting, EnvironmentStatus.Expired],
            [EnvironmentStatus.Failed] = [EnvironmentStatus.Provisioning, EnvironmentStatus.Ready, EnvironmentStatus.Deleting, EnvironmentStatus.Expired],
            [EnvironmentStatus.Expired] = [EnvironmentStatus.Deleting],
            [EnvironmentStatus.Deleting] = [EnvironmentStatus.Deleted],
            [EnvironmentStatus.Deleted] = []
        };

    public static bool CanTransition(EnvironmentStatus from, EnvironmentStatus to)
    {
        return AllowedTransitions.TryGetValue(from, out var targets) && targets.Contains(to);
    }

    public static void EnsureTransition(EnvironmentStatus from, EnvironmentStatus to)
    {
        if (!CanTransition(from, to))
        {
            throw new InvalidOperationException($"Environment cannot transition from '{from}' to '{to}'.");
        }
    }
}
