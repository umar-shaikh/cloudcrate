using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Options;
using CloudCrate.Infrastructure.Commands;
using CloudCrate.Infrastructure.Kubernetes;
using CloudCrate.Infrastructure.Persistence;
using CloudCrate.Infrastructure.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CloudCrate.Api;

public static class ApiRegistration
{
    public static IServiceCollection AddCloudCrateInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Postgres must be configured. Set it via appsettings or the ConnectionStrings__Postgres environment variable.");
        }

        services.AddDbContext<CloudCrateDbContext>(options => options.UseNpgsql(connectionString));

        services.Configure<PlatformOptions>(configuration.GetSection(PlatformOptions.SectionName));
        services.Configure<EnvironmentUrlOptions>(configuration.GetSection(EnvironmentUrlOptions.SectionName));
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<CatalogOptions>(configuration.GetSection(CatalogOptions.SectionName));
        services.Configure<KubernetesOptions>(configuration.GetSection(KubernetesOptions.SectionName));

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<CatalogSeeder>();
        services.AddScoped<IEnvironmentQueryService, EnvironmentQueryService>();
        services.AddScoped<IApplicationCatalogQueryService, ApplicationCatalogQueryService>();
        services.AddScoped<IActivityQueryService, ActivityQueryService>();
        services.AddScoped<IDashboardQueryService, DashboardQueryService>();
        services.AddScoped<IEnvironmentCommandService, EnvironmentCommandService>();
        services.AddScoped<IDatabaseHealthProbe, DatabaseHealthProbe>();
        services.AddSingleton<IKubernetesGateway, KubernetesGateway>();

        return services;
    }
}
