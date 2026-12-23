namespace CloudCrate.Application.Options;

public sealed class KubernetesOptions
{
    public const string SectionName = "CloudCrate:Kubernetes";

    public string? KubeConfigPath { get; set; }

    public string? Context { get; set; }

    public bool InCluster { get; set; }

    public int RequestTimeoutSeconds { get; set; } = 10;

    public string IngressClassName { get; set; } = "nginx";

    public string ManagedBy { get; set; } = "cloudcrate";

    public string ImagePullPolicy { get; set; } = "IfNotPresent";

    public int MaxLogLines { get; set; } = 500;

    public bool IsConfigured => InCluster || !string.IsNullOrWhiteSpace(KubeConfigPath);
}
