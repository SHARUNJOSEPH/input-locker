using InputLocker.Core.Engine;
using InputLocker.Core.Settings;

namespace InputLocker.Core.Tests;

public class OverlayTintTests
{
    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(120, 120.0 / 255.0)]
    [InlineData(247, 247.0 / 255.0)]
    [InlineData(255, 1.0)]
    public void OpacityFromAlpha_IsASingleConversion(int alpha, double expected)
    {
        Assert.Equal(expected, OverlayTint.OpacityFromAlpha(alpha), precision: 6);
    }

    [Theory]
    [InlineData(-50, 0.0)]
    [InlineData(300, 1.0)]
    public void OpacityFromAlpha_ClampsOutOfRange(int alpha, double expected)
    {
        Assert.Equal(expected, OverlayTint.OpacityFromAlpha(alpha), precision: 6);
    }

    [Fact]
    public void OpacityFromAlpha_DefaultAlphaIsNinetyPercent()
    {
        // Default alpha must render at 90% — clearly visible from the very first lock. The
        // window opacity is the only transparency control (the tint brush is opaque), so this
        // value is the actual coverage, not one factor of a product.
        Assert.Equal(AppSettings.DefaultAlpha, 230);
        Assert.Equal(0.90, OverlayTint.OpacityFromAlpha(AppSettings.DefaultAlpha), precision: 2);
    }
}
