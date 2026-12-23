using CloudCrate.Application.Naming;

namespace CloudCrate.UnitTests;

public sealed class EnvironmentUrlBuilderTests
{
    [Fact]
    public void Build_UsesPortWhenProvided()
    {
        var url = EnvironmentUrlBuilder.Build("cc-checkout-a1b2c3", "http", "localhost", 30080);

        Assert.Equal("http://cc-checkout-a1b2c3.localhost:30080", url);
    }

    [Fact]
    public void Build_OmitsPortWhenNull()
    {
        var url = EnvironmentUrlBuilder.Build("cc-checkout-a1b2c3", "https", "203.0.113.10.nip.io", null);

        Assert.Equal("https://cc-checkout-a1b2c3.203.0.113.10.nip.io", url);
    }

    [Fact]
    public void Build_RejectsUnsupportedSchemeAndPort()
    {
        Assert.Throws<ArgumentException>(() =>
            EnvironmentUrlBuilder.Build("cc-x-abc123", "ftp", "localhost", null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EnvironmentUrlBuilder.Build("cc-x-abc123", "http", "localhost", 70000));
    }
}
