using CloudCrate.Application.Options;
using CloudCrate.Infrastructure.Processing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CloudCrate.Worker;

public sealed partial class ReconciliationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<WorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<ReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<ReconciliationProcessor>();
                await processor.ReconcileAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogLoopFailed(logger, exception);
            }

            if (!await DelayAsync(stoppingToken))
            {
                break;
            }
        }
    }

    private async Task<bool> DelayAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.ReconciliationPollInterval > TimeSpan.Zero
            ? options.Value.ReconciliationPollInterval
            : TimeSpan.FromSeconds(60);
        try
        {
            await Task.Delay(interval, timeProvider, stoppingToken);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "CloudCrate reconciliation worker started.")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reconciliation worker loop iteration failed.")]
    private static partial void LogLoopFailed(ILogger logger, Exception exception);
}
