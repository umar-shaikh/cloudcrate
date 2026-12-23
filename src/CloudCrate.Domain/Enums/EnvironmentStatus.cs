namespace CloudCrate.Domain.Enums;

public enum EnvironmentStatus
{
    Pending,
    Provisioning,
    Ready,
    Failed,
    Deleting,
    Deleted,
    Expired
}
