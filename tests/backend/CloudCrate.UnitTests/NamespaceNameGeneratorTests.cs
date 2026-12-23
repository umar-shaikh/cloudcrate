using CloudCrate.Application.Naming;

namespace CloudCrate.UnitTests;

public sealed class NamespaceNameGeneratorTests
{
    [Fact]
    public void Generate_ProducesDnsCompatibleNameWithPrefixAndSuffix()
    {
        var result = NamespaceNameGenerator.Generate("Feature Checkout 42", "a1b2c3");

        Assert.Equal("cc-feature-checkout-42-a1b2c3", result);
    }

    [Fact]
    public void Generate_TruncatesLongNamesWithinDnsLimit()
    {
        var name = new string('a', 120);

        var result = NamespaceNameGenerator.Generate(name, "z9y8x7");

        Assert.True(result.Length <= NamespaceNameGenerator.MaxLength);
        Assert.StartsWith("cc-", result, StringComparison.Ordinal);
        Assert.EndsWith("-z9y8x7", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Generate_FallsBackToEnvSlugWhenNameHasNoAsciiAlphanumerics()
    {
        var result = NamespaceNameGenerator.Generate("!!! ???", "abc123");

        Assert.Equal("cc-env-abc123", result);
    }

    [Theory]
    [InlineData("ABC123")]
    [InlineData("abc")]
    [InlineData("abc12-")]
    public void Generate_RejectsInvalidSuffix(string suffix)
    {
        Assert.Throws<ArgumentException>(() => NamespaceNameGenerator.Generate("checkout", suffix));
    }

    [Fact]
    public void GenerateSuffix_ReturnsSixLowercaseAlphanumericCharacters()
    {
        for (var i = 0; i < 50; i++)
        {
            var suffix = NamespaceNameGenerator.GenerateSuffix();

            Assert.Equal(NamespaceNameGenerator.SuffixLength, suffix.Length);
            Assert.All(suffix, character => Assert.True(
                character is (>= 'a' and <= 'z') or (>= '0' and <= '9')));
        }
    }

    [Theory]
    [InlineData("  Checkout_Feature  ", "checkout-feature")]
    [InlineData("a---b", "a-b")]
    [InlineData("---", "")]
    public void Slugify_NormalizesInput(string input, string expected)
    {
        Assert.Equal(expected, NamespaceNameGenerator.Slugify(input));
    }
}
