namespace CloudCrate.Application.Kubernetes;

public sealed record EnvironmentDesiredSpec(
    Guid EnvironmentId,
    string EnvironmentName,
    string Namespace,
    string Host,
    string ApplicationId,
    string ApplicationName,
    string ApplicationVersion,
    string Image,
    int ContainerPort,
    int Replicas,
    string CpuRequest,
    string MemoryRequest,
    string CpuLimit,
    string MemoryLimit,
    string HealthPath,
    string ReadinessPath,
    string ManagedBy,
    string IngressClassName,
    string ImagePullPolicy);
