using InputLocker.Core.Update;

namespace InputLocker.Core.Tests;

public class UpdateVerifyTests
{
    [Fact]
    public void UnknownAsset_NeverVerifies()
    {
        // A release the installed build has no manifest entry for must be refused, not accepted.
        Assert.False(UpdateVerify.Verify("v9.9.9", "InputLocker.exe", "any"));
    }

    [Fact]
    public void EmptyLegacyEntry_NeverVerifies()
    {
        // v0.3.0 predates verification; its empty entry must fail closed, not open.
        Assert.False(UpdateVerify.Verify("v0.3.0", "InputLocker.exe", ""));
    }

    [Fact]
    public void MatchingHash_Verifies()
    {
        var hashes = new Dictionary<string, string>
        {
            ["v0.3.1|InputLocker.exe"] = "aabbcc",
        };
        Assert.True(UpdateVerify.VerifyWith(hashes, "v0.3.1", "InputLocker.exe", "AABBCC"));
    }

    [Fact]
    public void MismatchedHash_Fails()
    {
        var hashes = new Dictionary<string, string>
        {
            ["v0.3.1|InputLocker.exe"] = "aabbcc",
        };
        Assert.False(UpdateVerify.VerifyWith(hashes, "v0.3.1", "InputLocker.exe", "ddffee"));
    }

    [Fact]
    public void IsKnownAsset_RecognisesManifestEntriesOnly()
    {
        var hashes = new Dictionary<string, string> { ["v0.3.1|InputLocker.exe"] = "x" };
        Assert.True(UpdateVerify.IsKnownAssetWith(hashes, "v0.3.1", "InputLocker.exe"));
        Assert.False(UpdateVerify.IsKnownAssetWith(hashes, "v0.3.1", "NotInManifest.exe"));
    }
}
