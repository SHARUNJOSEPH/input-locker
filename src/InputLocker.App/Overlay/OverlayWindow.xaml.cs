using System;
using System.Windows;
using System.Windows.Interop;
using InputLocker.Core.Interop;

namespace InputLocker.App.Overlay;

/// <summary>
/// Full-virtual-desktop lock overlay: a non-activating, always-on-top, semi-transparent
/// window with a centered lock badge.
/// </summary>
/// <remarks>
/// <para>
/// The overlay must never take focus from the app it is covering: the HWND carries
/// <c>WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TOPMOST</c>, is shown with
/// <c>SWP_NOACTIVATE</c>, and answers <c>WM_MOUSEACTIVATE</c> with
/// <c>MA_NOACTIVATEANDEAT</c>.
/// </para>
/// <para>
/// <see cref="ShowLocked"/> and <see cref="HideOverlay"/> drive the HWND visibility through
/// <c>SetWindowPos</c> rather than WPF's <c>Show</c>/<c>Hide</c>, so revealing the overlay
/// cannot activate it. Window geometry is set through WPF's own DIP-based
/// <see cref="Window.Left"/>/<see cref="Window.Top"/>/<see cref="Window.Width"/>/
/// <see cref="Window.Height"/> from <see cref="SystemParameters.VirtualScreen*"/>, which is
/// DPI-correct under every awareness mode; the HWND call only raises and shows it.
/// </para>
/// </remarks>
public partial class OverlayWindow : Window
{
    private HwndSource? _source;
    private bool _prewarmed;
    private bool _shown;

    public OverlayWindow()
    {
        InitializeComponent();

        // Belt-and-braces: even before the ex-styles land, never activate on Show().
        ShowActivated = false;

        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>The HWND, or zero before the window has been realized.</summary>
    private IntPtr Hwnd => _source?.Handle ?? IntPtr.Zero;

    /// <summary>Current overlay opacity scale (0-1).</summary>
    public double OverlayOpacity
    {
        get => Opacity;
        set => Opacity = Math.Clamp(value, 0.0, 1.0);
    }

    /// <summary>Updates the hint line in the badge to the configured unlock hotkey.</summary>
    public void SetUnlockHint(string hotkey)
    {
        UnlockHint.Text = string.IsNullOrWhiteSpace(hotkey)
            ? "Press the unlock hotkey to unlock"
            : $"Press {hotkey} to unlock";
    }

    /// <summary>
    /// Realizes the HWND (and with it the applied ex-styles and composition target) without
    /// leaving the overlay on screen: show once fully transparent, then hide the HWND.
    /// </summary>
    public void Prewarm()
    {
        if (_prewarmed)
            return;

        _prewarmed = true;

        double restore = Opacity;
        Opacity = 0;
        Show();
        Opacity = restore;
        HideWindow();
    }

    /// <summary>Positions the overlay over the virtual desktop and makes it visible.</summary>
    public void ShowLocked()
    {
        if (!_prewarmed)
            Prewarm();

        PositionToVirtualDesktop();

        // Raise topmost and reveal without activating. Geometry was set via WPF properties.
        NativeMethods.SetWindowPos(
            Hwnd,
            NativeMethods.HWND_TOPMOST,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

        // Re-assert WPF's Topmost too: a later topmost window could otherwise sit above it.
        Topmost = true;
        _shown = true;
    }

    /// <summary>Hides the overlay without touching focus. Safe when already hidden.</summary>
    public void HideOverlay() => HideWindow();

    private void HideWindow()
    {
        if (Hwnd == IntPtr.Zero)
            return;

        NativeMethods.SetWindowPos(
            Hwnd,
            IntPtr.Zero,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE |
            NativeMethods.SWP_HIDEWINDOW);

        _shown = false;
    }

    // ---- HWND setup -------------------------------------------------------

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _source = (HwndSource)PresentationSource.FromVisual(this)!;

        long exStyle = NativeMethods.GetWindowLongPtr(Hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_NOACTIVATE
                 | NativeMethods.WS_EX_TOOLWINDOW
                 | NativeMethods.WS_EX_LAYERED
                 | NativeMethods.WS_EX_TOPMOST;
        NativeMethods.SetWindowLongPtr(Hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        // Force the new style to take effect and raise the window topmost, without activating it.
        NativeMethods.SetWindowPos(
            Hwnd,
            NativeMethods.HWND_TOPMOST,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);

        _source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case NativeMethods.WM_MOUSEACTIVATE:
                // A click on the overlay must neither activate it nor reach the window below.
                handled = true;
                return new IntPtr(NativeMethods.MA_NOACTIVATEANDEAT);

            case NativeMethods.WM_DISPLAYCHANGE:
                // Monitor added/removed or resolution changed: re-cover the desktop if visible.
                if (_shown)
                    PositionToVirtualDesktop();
                break;
        }

        return IntPtr.Zero;
    }

    // ---- Geometry ---------------------------------------------------------

    /// <summary>
    /// Sizes the window to the full virtual desktop (all monitors) and shifts the badge so it
    /// centers on the primary monitor rather than on the mid-point of a multi-monitor span.
    /// </summary>
    private void PositionToVirtualDesktop()
    {
        double vLeft = SystemParameters.VirtualScreenLeft;
        double vTop = SystemParameters.VirtualScreenTop;
        double vWidth = SystemParameters.VirtualScreenWidth;
        double vHeight = SystemParameters.VirtualScreenHeight;

        // Degenerate metrics (no display attached) — fall back to the primary screen.
        if (vWidth <= 0 || vHeight <= 0)
        {
            vLeft = 0;
            vTop = 0;
            vWidth = SystemParameters.PrimaryScreenWidth;
            vHeight = SystemParameters.PrimaryScreenHeight;
        }

        Left = vLeft;
        Top = vTop;
        Width = vWidth;
        Height = vHeight;

        // The primary monitor's origin is (0, 0) in desktop coordinates; the badge's own
        // centering centers it on the virtual desktop, so translate the difference in DIPs.
        double primaryCenterX = SystemParameters.PrimaryScreenWidth / 2.0;
        double primaryCenterY = SystemParameters.PrimaryScreenHeight / 2.0;
        BadgeOffset.X = primaryCenterX - (vLeft + vWidth / 2.0);
        BadgeOffset.Y = primaryCenterY - (vTop + vHeight / 2.0);
    }
}
