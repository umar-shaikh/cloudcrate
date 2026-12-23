namespace CloudCrate.Domain.Enums;

public enum ErrorCategory
{
    Unknown,
    KubernetesApiUnavailable,
    ProvisioningFailed,
    ImagePullFailed,
    ApplicationStartupFailure,
    ReadinessTimeout,
    CleanupFailed
}
