using System;
using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using InputLocker.Native;
using InputLocker.Services;
using InputLocker.Views;

namespace InputLocker;

public partial class App : System.Windows.Application
{
    private NotifyIcon? _trayIcon;
    private HookManager? _hookManager;
    private OverlayWindow? _overlayWindow;
    private bool _isLocked = false;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        InitializeHookManager();
        InitializeTrayIcon();
    }

    private void InitializeHookManager()
    {
        _hookManager = new HookManager();
        _hookManager.LockRequested += Lock;
        _hookManager.UnlockRequested += Unlock;
        _hookManager.InstallHooks();
    }

    private void InitializeTrayIcon()
    {
        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Text = "Input Locker (C# Native)",
            Visible = true
        };

        var contextMenu = new ContextMenuStrip();
        var lockMenuItem = new ToolStripMenuItem("🔒 Lock Input (F11)", null, (s, e) => ToggleLock());
        var exitMenuItem = new ToolStripMenuItem("Exit", null, (s, e) => ExitApplication());

        contextMenu.Items.Add(lockMenuItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(exitMenuItem);

        _trayIcon.ContextMenuStrip = contextMenu;
        _trayIcon.DoubleClick += (s, e) => ToggleLock();
    }

    public void ToggleLock()
    {
        if (_isLocked)
            Unlock();
        else
            Lock();
    }

    public void Lock()
    {
        if (_isLocked) return;
        _isLocked = true;

        if (_hookManager != null)
        {
            _hookManager.IsSwallowing = true;
        }

        // Show glass overlay
        _overlayWindow ??= new OverlayWindow();
        _overlayWindow.Show();

        // Confine cursor to top-left pixel to prevent interaction
        var rect = new NativeMethods.RECT(0, 0, 1, 1);
        NativeMethods.ClipCursor(ref rect);

        if (_trayIcon?.ContextMenuStrip?.Items[0] is ToolStripMenuItem item)
        {
            item.Text = "🔓 Unlock Input (Ctrl+Alt+Shift+U)";
        }
    }

    public void Unlock()
    {
        if (!_isLocked) return;
        _isLocked = false;

        // Release cursor confinement
        NativeMethods.ClipCursor(IntPtr.Zero);

        // Hide overlay
        _overlayWindow?.Hide();

        if (_hookManager != null)
        {
            _hookManager.IsSwallowing = false;
        }

        if (_trayIcon?.ContextMenuStrip?.Items[0] is ToolStripMenuItem item)
        {
            item.Text = "🔒 Lock Input (F11)";
        }
    }

    private void ExitApplication()
    {
        Unlock();
        _hookManager?.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ExitApplication();
        base.OnExit(e);
    }
}
