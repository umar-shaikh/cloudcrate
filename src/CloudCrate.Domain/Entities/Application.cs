namespace CloudCrate.Domain.Entities;

public sealed class Application
{
    private readonly List<ApplicationVersion> _versions = [];

    private Application()
    {
    }

    public Application(
        string id,
        string name,
        string description,
        string repositoryUrl,
        DateTimeOffset createdAt)
    {
        Id = id;
        Name = name;
        Description = description;
        RepositoryUrl = repositoryUrl;
        CreatedAt = createdAt.ToUniversalTime();
    }

    public string Id { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public string RepositoryUrl { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyCollection<ApplicationVersion> Versions => _versions;

    public ApplicationVersion AddVersion(
        Guid id,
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
        var applicationVersion = new ApplicationVersion(
            id,
            Id,
            version,
            imageRepository,
            imageTag,
            port,
            replicas,
            cpuRequest,
            memoryRequest,
            cpuLimit,
            memoryLimit,
            healthPath,
            readinessPath,
            isDefault,
            createdAt);

        _versions.Add(applicationVersion);
        return applicationVersion;
    }
}
