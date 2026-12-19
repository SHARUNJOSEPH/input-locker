using InputLocker.Core.Settings;

namespace InputLocker.Core.Tests;

public class WallpaperPolicyTests
{
    [Theory]
    [InlineData("C:\\pics\\stage.png")]
    [InlineData("C:\\pics\\stage.JPG")]
    [InlineData("C:\\pics\\stage.jpeg")]
    [InlineData("C:\\pics\\stage.bmp")]
    [InlineData("C:\\pics\\stage.gif")]
    public void SupportedImageExtensions_AreAccepted(string path)
    {
        Assert.Null(WallpaperPolicy.DescribeRejection(path));
    }

    [Theory]
    [InlineData("C:\\notes.txt")]
    [InlineData("C:\\video.mp4")]
    [InlineData("C:\\noextension")]
    public void OtherExtensions_AreRejectedWithAReason(string path)
    {
        string? reason = WallpaperPolicy.DescribeRejection(path);
        Assert.NotNull(reason);
        Assert.Contains("image", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_IsTreatedAsNoWallpaper_NotARejection(string path)
    {
        // Clearing the wallpaper is a valid state, not an error.
        Assert.Null(WallpaperPolicy.DescribeRejection(path));
    }
}
