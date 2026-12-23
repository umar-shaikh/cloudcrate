namespace CloudCrate.Application.Options;

public sealed class EnvironmentUrlOptions
{
    public const string SectionName = "CloudCrate:EnvironmentUrl";

    public string Scheme { get; set; } = "http";

    public string BaseDomain { get; set; } = "localhost";

    public int? Port { get; set; } = 30080;
}
