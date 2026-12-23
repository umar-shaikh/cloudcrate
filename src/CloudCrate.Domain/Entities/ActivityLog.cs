using CloudCrate.Domain.Enums;

namespace CloudCrate.Domain.Entities;

public sealed class ActivityLog
{
    private ActivityLog()
    {
    }

    public ActivityLog(
        Guid? environmentId,
        string? environmentName,
        ActivityType type,
        ActivitySeverity severity,
        string message,
        string? detailsJson,
        DateTimeOffset createdAt)
    {
        EnvironmentId = environmentId;
        EnvironmentName = environmentName;
        Type = type;
        Severity = severity;
        Message = message;
        DetailsJson = detailsJson;
        CreatedAt = createdAt.ToUniversalTime();
    }

    public long Id { get; private set; }

    public Guid? EnvironmentId { get; private set; }

    public string? EnvironmentName { get; private set; }

    public ActivityType Type { get; private set; }

    public ActivitySeverity Severity { get; private set; }

    public string Message { get; private set; } = string.Empty;

    public string? DetailsJson { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
