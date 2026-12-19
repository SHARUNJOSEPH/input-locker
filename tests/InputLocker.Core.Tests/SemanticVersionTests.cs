using InputLocker.Core.Update;

namespace InputLocker.Core.Tests;

public class SemanticVersionTests
{
    [Theory]
    [InlineData("v0.3.1", "0.3.0", true)]
    [InlineData("0.4.0", "0.3.0", true)]
    [InlineData("1.0.0", "0.3.0", true)]
    [InlineData("0.3.0", "0.3.0", false)]
    [InlineData("0.3.0", "0.3.1", false)]
    [InlineData("v0.2.12", "0.3.0", false)]
    public void IsNewer_StrictlyGreaterOnly(string remote, string local, bool expected)
    {
        Assert.Equal(expected, SemanticVersion.IsNewer(remote, local));
    }

    [Fact]
    public void IsNewer_PadsMissingSegments()
    {
        Assert.True(SemanticVersion.IsNewer("0.4", "0.3.0"));
        Assert.False(SemanticVersion.IsNewer("0.3", "0.3.0"));
        Assert.False(SemanticVersion.IsNewer("0.3.0", "0.3"));
    }

    [Fact]
    public void Parse_HandlesVPrefixAndGarbage()
    {
        Assert.Equal(new[] { 0, 3, 0 }, SemanticVersion.Parse("v0.3.0"));
        Assert.Equal(new[] { 0 }, SemanticVersion.Parse(""));
        Assert.Equal(new[] { 0 }, SemanticVersion.Parse(null));
    }
}
