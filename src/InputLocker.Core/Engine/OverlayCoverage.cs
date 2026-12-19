namespace InputLocker.Core.Engine;

/// <summary>
/// Geometry of the lock overlay.
/// </summary>
/// <remarks>
/// The overlay covers the <b>primary monitor only</b>. Secondary displays are deliberately left
/// uncovered so a staging machine can keep a projector / LED-wall feed clean while the operator
/// display shows the lock badge. Windows always places the primary monitor at (0, 0) in desktop
/// coordinates, so the overlay never follows the virtual-desktop origin — which is negative
/// whenever a monitor sits to the left of the primary.
/// </remarks>
public static class OverlayCoverage
{
    /// <summary>Pixel rectangle, in desktop coordinates.</summary>
    public readonly record struct Coverage(int Left, int Top, int Width, int Height)
    {
        /// <summary>False when there is no display to draw on.</summary>
        public bool IsUsable => Width > 0 && Height > 0;
    }

    /// <summary>
    /// Returns the primary-monitor rectangle. The virtual-desktop span is accepted so the caller
    /// does not have to special-case it, but it is intentionally not used: that is the whole
    /// point of covering the primary monitor only.
    /// </summary>
    public static Coverage PrimaryOnly(
        double virtualLeft,
        double virtualTop,
        double virtualWidth,
        double virtualHeight,
        double primaryWidth,
        double primaryHeight)
    {
        _ = virtualLeft;
        _ = virtualTop;
        _ = virtualWidth;
        _ = virtualHeight;

        int width = (int)Math.Round(primaryWidth);
        int height = (int)Math.Round(primaryHeight);

        // Degenerate metrics (no display attached / remote session): report unusable rather
        // than asking ClipCursor or a window to cover a zero or negative area.
        if (width <= 0 || height <= 0)
            return new Coverage(0, 0, 0, 0);

        return new Coverage(0, 0, width, height);
    }
}
