using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace InputLocker.App.UI;

/// <summary>
/// The notification-area icon and its context menu: Lock, Unlock, Settings, Recover, Exit,
/// plus a double-click shortcut that toggles lock/unlock.
/// </summary>
/// <remarks>
/// Every handler runs on the WPF UI thread: WinForms raises <see cref="NotifyIcon"/> and
/// <see cref="Forms.ToolStripMenuItem"/> events on its own message pump, so callbacks are
/// marshalled through the <see cref="Dispatcher"/> before touching state the rest of the app
/// owns. Icons are loaded once and kept alive; constructing one per state change would leak
/// GDI handles.
/// </remarks>
internal sealed class TrayIcon : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;

    private readonly Icon? _lockedIcon;
    private readonly Icon? _unlockedIcon;
    private readonly Icon _fallbackIcon;

    private readonly Forms.ToolStripMenuItem _lockItem;
    private readonly Forms.ToolStripMenuItem _unlockItem;

    private bool _isLocked;
    private bool _disposed;

    /// <param name="onLock">Invoked on the UI thread for Lock / double-click.</param>
    /// <param name="onUnlock">Invoked on the UI thread for Unlock / double-click.</param>
    /// <param name="onSettings">Invoked on the UI thread for Settings.</param>
    /// <param name="onRecover">Invoked on the UI thread for Recover.</param>
    /// <param name="onExit">Invoked on the UI thread for Exit.</param>
    public TrayIcon(
        Action onLock,
        Action onUnlock,
        Action onSettings,
        Action onRecover,
        Action onExit)
    {
        _dispatcher = System.Windows.Application.Current?.Dispatcher
            ?? throw new InvalidOperationException("TrayIcon requires a running WPF application.");

        _lockedIcon = LoadPngIcon("Assets/tray_locked.png");
        _unlockedIcon = LoadPngIcon("Assets/tray_unlocked.png");
        _fallbackIcon = SystemIcons.Shield;

        _lockItem = new Forms.ToolStripMenuItem("Lock", null, (_, _) => Invoke(onLock));
        _unlockItem = new Forms.ToolStripMenuItem("Unlock", null, (_, _) => Invoke(onUnlock));
        var settingsItem = new Forms.ToolStripMenuItem("Settings…", null, (_, _) => Invoke(onSettings));
        var recoverItem = new Forms.ToolStripMenuItem("Recover", null, (_, _) => Invoke(onRecover));
        var exitItem = new Forms.ToolStripMenuItem("Exit", null, (_, _) => Invoke(onExit));

        _menu = new Forms.ContextMenuStrip();
        _menu.Items.AddRange(new Forms.ToolStripItem[]
        {
            _lockItem,
            _unlockItem,
            new Forms.ToolStripSeparator(),
            settingsItem,
            recoverItem,
            new Forms.ToolStripSeparator(),
            exitItem,
        });

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _unlockedIcon ?? _fallbackIcon,
            Text = "Input Locker",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _notifyIcon.DoubleClick += (_, _) => Invoke(() =>
        {
            if (_isLocked)
                onUnlock();
            else
                onLock();
        });

        SetLocked(false);
    }

    /// <summary>Swaps the icon/menu state and the tooltip to match the lock state.</summary>
    public void SetLocked(bool isLocked)
    {
        _isLocked = isLocked;

        if (_disposed)
            return;

        _notifyIcon.Icon = (isLocked ? _lockedIcon : _unlockedIcon) ?? _fallbackIcon;
        _notifyIcon.Text = isLocked ? "Input Locker — LOCKED" : "Input Locker — Unlocked";

        // Only the action that would change state is enabled.
        _lockItem.Enabled = !isLocked;
        _unlockItem.Enabled = isLocked;
    }

    /// <summary>Shows a balloon tip; used for non-fatal startup failures.</summary>
    public void ShowBalloon(string title, string message)
    {
        if (_disposed)
            return;

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.ShowBalloonTip(4000);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        // Hide and dispose first so no events can fire while the menu is torn down.
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();

        // Icons converted from a PNG bitmap are owned by us; the fallback is a shared system
        // icon and must not be disposed.
        _lockedIcon?.Dispose();
        _unlockedIcon?.Dispose();
    }

    // ---- Helpers ----------------------------------------------------------

    private void Invoke(Action action)
    {
        if (action is null || _disposed || _dispatcher.HasShutdownStarted)
            return;

        // Never run app logic on WinForms' pump; hop to the WPF dispatcher.
        try
        {
            _dispatcher.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // Dispatcher shut down between the check and the call.
        }
    }

    /// <summary>
    /// Loads a PNG packaged as a WPF resource (<c>Assets/…</c>) and converts it to an
    /// <see cref="Icon"/>. Returns null when the resource is missing or malformed so the
    /// caller can fall back.
    /// </summary>
    private static Icon? LoadPngIcon(string resourceName)
    {
        try
        {
            var uri = new Uri(
                "pack://application:,,,/InputLocker;component/" + resourceName, UriKind.Absolute);
            System.Windows.Resources.StreamResourceInfo? info =
                System.Windows.Application.GetResourceStream(uri);
            if (info is null)
                return null;

            using Stream stream = info.Stream;
            using var bitmap = new Bitmap(stream);
            return ToIcon(bitmap);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Converts a square bitmap to an icon by way of its HICON, then frees the HICON. The
    /// source is 64 px; it is scaled to the shell's small-icon metric so the tray renders it
    /// crisply at the current DPI.
    /// </summary>
    private static Icon ToIcon(Bitmap bitmap)
    {
        Drawing.Size target = Forms.SystemInformation.SmallIconSize;
        int size = target.Width > 0 ? target.Width : Math.Min(bitmap.Width, bitmap.Height);
        using var square = new Bitmap(bitmap, new Drawing.Size(size, size));
        IntPtr handle = square.GetHicon();
        try
        {
            using Icon icon = Icon.FromHandle(handle);
            // Clone so the returned icon is detached from the HICON we free below.
            return (Icon)icon.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
