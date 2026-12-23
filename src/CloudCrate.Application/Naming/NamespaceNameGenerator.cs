using System.Security.Cryptography;
using System.Text;

namespace CloudCrate.Application.Naming;

public static class NamespaceNameGenerator
{
    public const string Prefix = "cc-";
    public const int SuffixLength = 6;
    public const int MaxLength = 63;

    private const string SuffixAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
    private const int MaxSlugLength = MaxLength - 4 - SuffixLength;

    public static string Generate(string environmentName, string suffix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        ValidateSuffix(suffix);

        var slug = Slugify(environmentName);
        if (slug.Length > MaxSlugLength)
        {
            slug = slug[..MaxSlugLength].TrimEnd('-');
        }

        if (slug.Length == 0)
        {
            slug = "env";
        }

        return $"{Prefix}{slug}-{suffix}";
    }

    public static string GenerateSuffix()
    {
        var chars = new char[SuffixLength];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = SuffixAlphabet[RandomNumberGenerator.GetInt32(SuffixAlphabet.Length)];
        }

        return new string(chars);
    }

    public static string Slugify(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var builder = new StringBuilder(value.Length);
        var previousWasDash = false;

        foreach (var character in value.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
                previousWasDash = false;
            }
            else if (builder.Length > 0 && !previousWasDash)
            {
                builder.Append('-');
                previousWasDash = true;
            }
        }

        return builder.ToString().TrimEnd('-');
    }

    private static void ValidateSuffix(string suffix)
    {
        if (suffix.Length != SuffixLength)
        {
            throw new ArgumentException($"Suffix must be exactly {SuffixLength} characters.", nameof(suffix));
        }

        foreach (var character in suffix)
        {
            if (character is not ((>= 'a' and <= 'z') or (>= '0' and <= '9')))
            {
                throw new ArgumentException("Suffix must contain only lowercase ASCII letters and digits.", nameof(suffix));
            }
        }
    }
}
