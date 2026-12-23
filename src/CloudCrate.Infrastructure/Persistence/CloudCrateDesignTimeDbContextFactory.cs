using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CloudCrate.Infrastructure.Persistence;

public sealed class CloudCrateDesignTimeDbContextFactory : IDesignTimeDbContextFactory<CloudCrateDbContext>
{
    public CloudCrateDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CLOUDRATE_DB_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=cloudcrate_design;Username=cloudcrate;Password=design-time-placeholder";

        var options = new DbContextOptionsBuilder<CloudCrateDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new CloudCrateDbContext(options);
    }
}
