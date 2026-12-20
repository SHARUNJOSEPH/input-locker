using InputLocker.Core.Update;

namespace InputLocker.Core.Tests;

public class DownloadGuardTests
{
    [Theory]
    [InlineData("https://github.com/SHARUNJOSEPH/input-locker/releases/download/v0.3.1/InputLocker.exe")]
    [InlineData("https://objects.githubusercontent.com/whatever/InputLocker.exe")]
    [InlineData("https://release-assets.githubusercontent.com/whatever/InputLocker.exe")]
    public void AllowedHosts_AreAccepted(string url)
    {
        Assert.True(DownloadGuard.IsAllowedUrl(url));
    }

    [Theory]
    [InlineData("http://github.com/x.exe")]                                   // not https
    [InlineData("https://attacker.example.com/InputLocker.exe")]               // unknown host
    [InlineData("https://evil.github.com.evil.example.com/InputLocker.exe")]   // suffix trick
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("github.com/SHARUNJOSEPH/input-locker")]                      // relative
    public void OtherHostsAndSchemes_AreRejected(string? url)
    {
        Assert.False(DownloadGuard.IsAllowedUrl(url));
    }

    [Fact]
    public void IsAllowedUrl_RejectsHostLookalikes()
    {
        // An exact-host check must not be fooled by subdomain tricks.
        Assert.False(DownloadGuard.IsAllowedUrl("https://github.com.attacker.example.com/x.exe"));
        Assert.False(DownloadGuard.IsAllowedUrl("https://notgithub.com/x.exe"));
    }
}
