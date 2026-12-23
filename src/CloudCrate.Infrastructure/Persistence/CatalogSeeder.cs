using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CloudCrate.Infrastructure.Persistence;

internal static class CatalogSeedData
{
    internal const string SampleAppId = "sample-app";
    internal static readonly Guid SampleAppVersion100Id = Guid.Parse("6f0e4d8a-5c3b-4f7e-9a11-2b8c7d6e5f40");
    internal static readonly Guid SampleAppVersion110Id = Guid.Parse("8a2d6f1c-7b4e-4c9a-b3d5-1e0f9a8b7c62");
}

public sealed class CatalogSeeder(CloudCrateDbContext db, IOptions<CatalogOptions> options)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var registry = options.Value.ImageRegistry.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(registry))
        {
            throw new InvalidOperationException("CloudCrate:Catalog:ImageRegistry must be configured.");
        }

        var application = await db.Applications
            .Include(a => a.Versions)
            .SingleOrDefaultAsync(a => a.Id == CatalogSeedData.SampleAppId, cancellationToken);

        if (application is null)
        {
            application = new ApplicationEntity(
                CatalogSeedData.SampleAppId,
                "Sample Application",
                "Reference application exposing health, readiness and application information endpoints.",
                string.Empty,
                DateTimeOffset.UtcNow);
            db.Applications.Add(application);
        }

        EnsureVersion(
            application,
            CatalogSeedData.SampleAppVersion100Id,
            "1.0.0",
            registry,
            "1.0.0",
            cpuRequest: "50m",
            memoryRequest: "64Mi",
            cpuLimit: "250m",
            memoryLimit: "128Mi",
            isDefault: true);

        EnsureVersion(
            application,
            CatalogSeedData.SampleAppVersion110Id,
            "1.1.0",
            registry,
            "1.1.0",
            cpuRequest: "50m",
            memoryRequest: "64Mi",
            cpuLimit: "250m",
            memoryLimit: "160Mi",
            isDefault: false);

        await db.SaveChangesAsync(cancellationToken);
    }

    private static void EnsureVersion(
        ApplicationEntity application,
        Guid id,
        string version,
        string registry,
        string imageTag,
        string cpuRequest,
        string memoryRequest,
        string cpuLimit,
        string memoryLimit,
        bool isDefault)
    {
        if (application.Versions.Any(v => string.Equals(v.Version, version, StringComparison.Ordinal)))
        {
            return;
        }

        application.AddVersion(
            id,
            version,
            $"{registry}/cloudcrate-sample-app",
            imageTag,
            port: 8080,
            replicas: 1,
            cpuRequest,
            memoryRequest,
            cpuLimit,
            memoryLimit,
            healthPath: "/healthz",
            readinessPath: "/readyz",
            isDefault,
            DateTimeOffset.UtcNow);
    }
}
