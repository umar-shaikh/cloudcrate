namespace CloudCrate.Application.Options;

public sealed class WorkerOptions
{
    public const string SectionName = "CloudCrate:Worker";

    public TimeSpan OperationPollInterval { get; set; } = TimeSpan.FromSeconds(3);

    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(2);

    public int MaxOperationAttempts { get; set; } = 5;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan ReadinessTimeout { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan ReadinessPollInterval { get; set; } = TimeSpan.FromSeconds(3);

    public TimeSpan CleanupTimeout { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan CleanupPollInterval { get; set; } = TimeSpan.FromSeconds(3);

    public TimeSpan ExpirationPollInterval { get; set; } = TimeSpan.FromSeconds(30);

    public int ExpirationBatchSize { get; set; } = 50;

    public TimeSpan ReconciliationPollInterval { get; set; } = TimeSpan.FromSeconds(60);

    public int ReconciliationBatchSize { get; set; } = 50;
}
