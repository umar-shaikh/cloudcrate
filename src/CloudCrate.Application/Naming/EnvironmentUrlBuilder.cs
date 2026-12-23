namespace CloudCrate.Application.Naming;

public static class EnvironmentUrlBuilder
{
    public static string Build(string namespaceName, string scheme, string baseDomain, int? port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDomain);

        if (scheme is not ("http" or "https"))
        {
            throw new ArgumentException("Scheme must be 'http' or 'https'.", nameof(scheme));
        }

        if (port is not null and (< 1 or > 65_535))
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        var host = BuildHost(namespaceName, baseDomain);
        return port is null
            ? $"{scheme}://{host}"
            : $"{scheme}://{host}:{port}";
    }

    public static string BuildHost(string namespaceName, string baseDomain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDomain);

        return $"{namespaceName}.{baseDomain.Trim('.')}".ToLowerInvariant();
    }
}
