using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Domain.Entities;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CloudCrate.Infrastructure.Queries;

public sealed class ApplicationCatalogQueryService(CloudCrateDbContext db) : IApplicationCatalogQueryService
{
    public async Task<IReadOnlyList<ApplicationDto>> ListAsync(CancellationToken cancellationToken)
    {
        var applications = await db.Applications
            .AsNoTracking()
            .Include(a => a.Versions)
            .OrderBy(a => a.Name)
            .ToListAsync(cancellationToken);

        return applications.Select(ToDto).ToList();
    }

    public async Task<ApplicationDto?> GetAsync(string id, CancellationToken cancellationToken)
    {
        var application = await db.Applications
            .AsNoTracking()
            .Include(a => a.Versions)
            .SingleOrDefaultAsync(a => a.Id == id, cancellationToken);

        return application is null ? null : ToDto(application);
    }

    private static ApplicationDto ToDto(ApplicationEntity application)
    {
        var versions = application.Versions
            .OrderByDescending(v => v.Version, StringComparer.Ordinal)
            .Select(v => new ApplicationVersionDto(
                v.Id,
                v.Version,
                v.ImageRepository,
                v.ImageTag,
                v.Port,
                v.Replicas,
                v.CpuRequest,
                v.MemoryRequest,
                v.CpuLimit,
                v.MemoryLimit,
                v.HealthPath,
                v.ReadinessPath,
                v.IsDefault))
            .ToList();

        return new ApplicationDto(
            application.Id,
            application.Name,
            application.Description,
            application.RepositoryUrl,
            application.CreatedAt,
            versions);
    }
}
