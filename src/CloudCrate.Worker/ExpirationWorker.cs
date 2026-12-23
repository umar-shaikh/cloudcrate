using CloudCrate.Application.Options;
using CloudCrate.Infrastructure.Processing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CloudCrate.Worker;

public sealed partial class ExpirationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<WorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<ExpirationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger);

        while (!stoppingToken.IsCancellationRequested)
        {
            var expired = 0;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<ExpirationProcessor>();
                expired = await processor.ExpireDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogLoopFailed(logger, exception);
            }

            var batchSize = Math.Clamp(options.Value.ExpirationBatchSize, 1, 500);
            if (expired < batchSize && !await DelayAsync(stoppingToken))
            {
                break;
            }
        }
    }

    private async Task<bool> DelayAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.ExpirationPollInterval > TimeSpan.Zero
            ? options.Value.ExpirationPollInterval
            : TimeSpan.FromSeconds(30);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "CloudCrate expiration worker started.")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Expiration worker loop iteration failed.")]
    private static partial void LogLoopFailed(ILogger logger, Exception exception);
}
