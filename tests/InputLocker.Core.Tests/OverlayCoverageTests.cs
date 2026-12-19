using InputLocker.Core.Engine;

namespace InputLocker.Core.Tests;

public class OverlayCoverageTests
{
    [Fact]
    public void PrimaryOnly_IgnoresTheVirtualDesktopSpan()
    {
        // Primary 1920x1080; a second monitor to the right extends the virtual desktop.
        var rect = OverlayCoverage.PrimaryOnly(
            virtualLeft: 0, virtualTop: 0, virtualWidth: 3840, virtualHeight: 1080,
            primaryWidth: 1920, primaryHeight: 1080);

        Assert.Equal(0, rect.Left);
        Assert.Equal(0, rect.Top);
        Assert.Equal(1920, rect.Width);
        Assert.Equal(1080, rect.Height);
    }

    [Fact]
    public void PrimaryOnly_IgnoresAMonitorLeftOfPrimary()
    {
        // A monitor to the LEFT makes the virtual origin negative. The primary monitor is
        // still at (0,0) in Windows desktop coordinates, so the overlay must not shift left.
        var rect = OverlayCoverage.PrimaryOnly(
            virtualLeft: -1920, virtualTop: -200, virtualWidth: 3840, virtualHeight: 1280,
            primaryWidth: 1920, primaryHeight: 1080);

        Assert.Equal(0, rect.Left);
        Assert.Equal(0, rect.Top);
        Assert.Equal(1920, rect.Width);
        Assert.Equal(1080, rect.Height);
    }

    [Fact]
    public void PrimaryOnly_FallsBackWhenMetricsAreDegenerate()
    {
        var rect = OverlayCoverage.PrimaryOnly(
            virtualLeft: 0, virtualTop: 0, virtualWidth: 0, virtualHeight: 0,
            primaryWidth: 0, primaryHeight: 0);

        Assert.Equal(0, rect.Width);
        Assert.Equal(0, rect.Height);
        Assert.False(rect.IsUsable);
    }

    [Fact]
    public void PrimaryOnly_IsUsableForNormalMetrics()
    {
        var rect = OverlayCoverage.PrimaryOnly(0, 0, 1920, 1080, 1920, 1080);
        Assert.True(rect.IsUsable);
    }
}
