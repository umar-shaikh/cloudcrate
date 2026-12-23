namespace CloudCrate.Application.Options;

public sealed class AuthOptions
{
    public const string SectionName = "CloudCrate:Auth";

    public string OperatorKeyHash { get; set; } = string.Empty;

    public int SessionMinutes { get; set; } = 480;

    public string CookieName { get; set; } = "cloudcrate.session";

    public string CookieSecurePolicy { get; set; } = "SameAsRequest";

    public int LoginPermitLimit { get; set; } = 5;

    public int LoginWindowSeconds { get; set; } = 60;
}
