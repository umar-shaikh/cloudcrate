using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CloudCrate.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    private const long MigrationLockKey = 4_817_223_901L;

    public static async Task InitializeAsync(
        this CloudCrateDbContext db,
        CatalogSeeder seeder,
        CancellationToken cancellationToken = default)
    {
        var connectionString = db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");

        await using var lockConnection = new NpgsqlConnection(connectionString);
        await lockConnection.OpenAsync(cancellationToken);

        await using (var lockCommand = new NpgsqlCommand("SELECT pg_advisory_lock($1)", lockConnection))
        {
            lockCommand.Parameters.Add(new NpgsqlParameter { Value = MigrationLockKey });
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        try
        {
            await db.Database.MigrateAsync(cancellationToken);
            await seeder.SeedAsync(cancellationToken);
        }
        finally
        {
            await using var unlockCommand = new NpgsqlCommand("SELECT pg_advisory_unlock($1)", lockConnection);
            unlockCommand.Parameters.Add(new NpgsqlParameter { Value = MigrationLockKey });
            await unlockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}
