using InputLocker.Core.Update;

namespace InputLocker.Core.Tests;

public class UpdateVerifyTests
{
    private const string Good = "390ab13d569665542b268e0358b23884eddb7a68fe75d05997c75452e009f29a";

    [Fact]
    public void MatchingDigest_Verifies_CaseInsensitive()
    {
        Assert.True(UpdateVerify.VerifyDigest($"sha256:{Good}", Good.ToUpperInvariant()));
    }

    [Fact]
    public void MismatchedDigest_Fails()
    {
        Assert.False(UpdateVerify.VerifyDigest($"sha256:{Good}", new string('0', 64)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]                                   // v0.3.0-era assets had no digest
    [InlineData("sha256:")]                               // empty hash
    [InlineData("md5:" + "390ab13d569665542b268e0358b23884")] // wrong algorithm
    [InlineData("390ab13d569665542b268e0358b23884eddb7a68fe75d05997c75452e009f29a")] // missing prefix
    [InlineData("sha256:nothex")]
    public void MissingOrMalformedDigest_FailsClosed(string? expected)
    {
        Assert.False(UpdateVerify.VerifyDigest(expected, Good));
    }

    [Fact]
    public void EmptyActualHash_Fails()
    {
        Assert.False(UpdateVerify.VerifyDigest($"sha256:{Good}", ""));
    }
}
