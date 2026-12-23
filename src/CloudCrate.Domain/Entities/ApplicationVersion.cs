namespace CloudCrate.Domain.Entities;

public sealed class ApplicationVersion
{
    private ApplicationVersion()
    {
    }

    internal ApplicationVersion(
        Guid id,
        string applicationId,
        string version,
        string imageRepository,
        string imageTag,
        int port,
        int replicas,
        string cpuRequest,
        string memoryRequest,
        string cpuLimit,
        string memoryLimit,
        string healthPath,
        string readinessPath,
        bool isDefault,
        DateTimeOffset createdAt)
    {
        Id = id;
        ApplicationId = applicationId;
        Version = version;
        ImageRepository = imageRepository;
        ImageTag = imageTag;
        Port = port;
        Replicas = replicas;
        CpuRequest = cpuRequest;
        MemoryRequest = memoryRequest;
        CpuLimit = cpuLimit;
        MemoryLimit = memoryLimit;
        HealthPath = healthPath;
        ReadinessPath = readinessPath;
        IsDefault = isDefault;
        CreatedAt = createdAt.ToUniversalTime();
    }

    public Guid Id { get; private set; }

    public string ApplicationId { get; private set; } = string.Empty;

    public string Version { get; private set; } = string.Empty;

    public string ImageRepository { get; private set; } = string.Empty;

    public string ImageTag { get; private set; } = string.Empty;

    public int Port { get; private set; }

    public int Replicas { get; private set; }

    public string CpuRequest { get; private set; } = string.Empty;

    public string MemoryRequest { get; private set; } = string.Empty;

    public string CpuLimit { get; private set; } = string.Empty;

    public string MemoryLimit { get; private set; } = string.Empty;

    public string HealthPath { get; private set; } = string.Empty;

    public string ReadinessPath { get; private set; } = string.Empty;

    public bool IsDefault { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
