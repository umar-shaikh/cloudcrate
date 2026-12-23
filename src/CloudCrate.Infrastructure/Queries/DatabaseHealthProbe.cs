using System.Diagnostics;
using CloudCrate.Application.Abstractions;

namespace CloudCrate.Infrastructure.Queries;

public sealed class DatabaseHealthProbe(Persistence.CloudCrateDbContext db) : IDatabaseHealthProbe
{
    public async Task<DatabaseHealth> CheckAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var available = await db.Database.CanConnectAsync(cancellationToken);
            stopwatch.Stop();
            return new DatabaseHealth(available, stopwatch.ElapsedMilliseconds, available ? null : "Database did not respond.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            stopwatch.Stop();
            return new DatabaseHealth(false, stopwatch.ElapsedMilliseconds, "Database connection failed.");
        }
    }
}
