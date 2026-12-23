namespace CloudCrate.Application.Options;

public sealed class PlatformOptions
{
    public const string SectionName = "CloudCrate:Platform";

    public int MinLifetimeMinutes { get; set; } = 15;

    public int DefaultLifetimeMinutes { get; set; } = 60;

    public int MaxLifetimeDays { get; set; } = 7;

    public int MaxEnvironmentNameLength { get; set; } = 40;

    public int DefaultPageSize { get; set; } = 20;

    public int MaxPageSize { get; set; } = 100;
}
