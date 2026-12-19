using InputLocker.Core.Settings;

namespace InputLocker.Core.Tests;

public class AboutInfoTests
{
    [Fact]
    public void FormatVersion_DropsTrailingZeroRevision()
    {
        Assert.Equal("v1.0.0", AboutInfo.FormatVersion(new Version(1, 0, 0, 0)));
    }

    [Fact]
    public void FormatVersion_KeepsNonZeroRevision()
    {
        Assert.Equal("v1.2.3.4", AboutInfo.FormatVersion(new Version(1, 2, 3, 4)));
    }

    [Fact]
    public void AllShippedLinks_AreAllowedByPolicy()
    {
        Assert.True(LinkPolicy.IsAllowed(AboutInfo.RepoUrl));
        Assert.True(LinkPolicy.IsAllowed(AboutInfo.ReleasesUrl));
        Assert.True(LinkPolicy.IsAllowed(AboutInfo.IssuesUrl));
        Assert.True(LinkPolicy.IsAllowed(AboutInfo.LinkedInUrl));
        Assert.True(LinkPolicy.IsAllowed(AboutInfo.CreatorGitHubUrl));
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://github.com/SHARUNJOSEPH/input-locker")]
    [InlineData("https://evil.example.com/")]
    [InlineData("")]
    [InlineData(null)]
    public void LinkPolicy_RejectsUnsafeOrUnknownUrls(string? url)
    {
        Assert.False(LinkPolicy.IsAllowed(url));
    }
}
