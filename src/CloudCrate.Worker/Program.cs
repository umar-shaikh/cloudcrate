using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Options;
using CloudCrate.Infrastructure.Kubernetes;
using CloudCrate.Infrastructure.Persistence;
using CloudCrate.Infrastructure.Processing;
using CloudCrate.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:Postgres must be configured. Set it via appsettings or the ConnectionStrings__Postgres environment variable.");
}

builder.Services.AddDbContext<CloudCrateDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.Configure<EnvironmentUrlOptions>(
    builder.Configuration.GetSection(EnvironmentUrlOptions.SectionName));
builder.Services.Configure<CatalogOptions>(
    builder.Configuration.GetSection(CatalogOptions.SectionName));
builder.Services.Configure<KubernetesOptions>(
    builder.Configuration.GetSection(KubernetesOptions.SectionName));
builder.Services.Configure<WorkerOptions>(
    builder.Configuration.GetSection(WorkerOptions.SectionName));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<CatalogSeeder>();
builder.Services.AddSingleton<IKubernetesGateway, KubernetesGateway>();
builder.Services.AddScoped<OperationProcessor>();
builder.Services.AddScoped<ExpirationProcessor>();
builder.Services.AddScoped<ReconciliationProcessor>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<ExpirationWorker>();
builder.Services.AddHostedService<ReconciliationWorker>();

var host = builder.Build();

await using (var scope = host.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
    var seeder = scope.ServiceProvider.GetRequiredService<CatalogSeeder>();
    await db.InitializeAsync(seeder);
}

await host.RunAsync();
