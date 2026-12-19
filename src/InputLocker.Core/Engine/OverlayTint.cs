namespace InputLocker.Core.Engine;

/// <summary>
/// Converts the stored 0-255 overlay alpha into a WPF window opacity.
/// </summary>
/// <remarks>
/// Exactly one transparency mechanism must apply. The overlay's XAML background brush already
/// carries its own alpha, so the window opacity is the single slider-driven control; multiplying
/// the two (as an earlier version did) made the lock layer far dimmer than the slider implied.
/// </remarks>
public static class OverlayTint
{
    /// <summary>Maps <paramref name="alpha"/> (0-255) to a 0.0-1.0 window opacity, clamped.</summary>
    public static double OpacityFromAlpha(int alpha)
    {
        int clamped = Math.Clamp(alpha, 0, 255);
        return clamped / 255.0;
    }
}
