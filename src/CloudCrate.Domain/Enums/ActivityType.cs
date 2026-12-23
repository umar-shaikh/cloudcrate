namespace CloudCrate.Domain.Enums;

public enum ActivityType
{
    Created,
    ProvisioningStarted,
    ProvisioningSucceeded,
    ProvisioningFailed,
    BecameUnhealthy,
    Recovered,
    Restarted,
    Redeployed,
    Extended,
    DeletionRequested,
    Expired,
    CleanupSucceeded,
    CleanupFailed,
    ManualDelete
}
