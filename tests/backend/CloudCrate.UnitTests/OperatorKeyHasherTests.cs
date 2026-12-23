using CloudCrate.Application.Security;

namespace CloudCrate.UnitTests;

public sealed class OperatorKeyHasherTests
{
    [Fact]
    public void Verify_AcceptsMatchingKeyAndRejectsWrongKey()
    {
        var hash = OperatorKeyHasher.Hash("correct horse battery staple", iterations: 10_000);

        Assert.True(OperatorKeyHasher.Verify("correct horse battery staple", hash));
        Assert.False(OperatorKeyHasher.Verify("wrong key", hash));
    }

    [Fact]
    public void Hash_UsesRandomSalt()
    {
        var first = OperatorKeyHasher.Hash("same-key", iterations: 10_000);
        var second = OperatorKeyHasher.Hash("same-key", iterations: 10_000);

        Assert.NotEqual(first, second);
        Assert.True(OperatorKeyHasher.Verify("same-key", first));
        Assert.True(OperatorKeyHasher.Verify("same-key", second));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("pbkdf2-sha256$999$c2FsdA==$aGFzaA==")]
    [InlineData("pbkdf2-sha256$10000$not-base64$not-base64")]
    [InlineData("md5$10000$c2FsdA==$aGFzaA==")]
    public void Verify_ReturnsFalseForMalformedHash(string encodedHash)
    {
        Assert.False(OperatorKeyHasher.Verify("candidate-key", encodedHash));
    }

    [Fact]
    public void Hash_RejectsWeakIterationCountAndEmptyKey()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OperatorKeyHasher.Hash("key", iterations: 1_000));
        Assert.Throws<ArgumentException>(() => OperatorKeyHasher.Hash(string.Empty));
    }
}
