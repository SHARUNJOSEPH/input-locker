using System;
using System.Collections.Generic;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using InputLocker.App.Overlay;
using InputLocker.App.UI;
using InputLocker.Core.Engine;
using InputLocker.Core.Hooks;
using InputLocker.Core.Settings;
using InputLocker.Core.Telemetry;
using InputLocker.Core.Update;

namespace InputLocker.App;

/// <summary>
/// Elevate tray application host: owns the single-instance gate, settings, the input engine,
/// the tray icon, the overlay and the password-gated unlock flow.
/// </summary>
/// <remarks>
/// <para>
/// Shutdown is explicit (<see cref="Application.ShutdownMode"/> is
/// <c>OnExplicitShutdown</c>) because there is no main window; the app lives in the tray and
/// exits only from its menu. Startup with no UI is the norm (autostart passes
/// <c>--minimized</c>, which is accepted and makes no difference to a tray-only shell, but
/// is parsed so an unknown argument can never crash startup).
/// </para>
/// <para>
/// Every hotkey callback arrives on the hook thread and is marshalled to the dispatcher.
/// Fatal-exception paths and <see cref="OnExit"/> both run the same restore sequence —
/// <see cref="LockerEngine.ForceReset"/> (cursor, devices, swallowing) then
/// <see cref="HookService.Uninstall"/> — so no exit can leave input swallowed or the cursor
/// hidden.
/// </para>
/// </remarks>
public partial class App : System.Windows.Application
{
    private SettingsStore? _settingsStore;
    private AppSettings? _settings;
    private HookService? _hooks;
    private ToggleableDeviceControl? _togglableDevices;
    private CursorGuard? _cursor;
    private LockerEngine? _engine;
    private TrayIcon? _tray;
    private OverlayWindow? _overlay;

    // Single instance of the settings window; reused (never stacked) across opens.
    private SettingsWindow? _settingsWindow;

    private AptabaseTelemetry? _telemetry;

    private bool _passwordDialogOpen;

    // Guards the one-shot teardown so the exception handlers and OnExit cannot both run it.
    private int _cleanupStarted;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
    }

    // ---- Startup ----------------------------------------------------------

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Unknown arguments are ignored on purpose (autostart passes "--minimized"; older
        // shims may pass others). "Minimized" has no visible effect in a tray-only shell.
        bool startMinimized = e.Args.Any(
            a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        // The self-updater relaunches with "--no-lock" so an update never drops the user
        // straight behind the overlay.
        bool skipLock = e.Args.Any(
            a => string.Equals(a, "--no-lock", StringComparison.OrdinalIgnoreCase));

        if (!SingleInstance.Acquire(OnSecondInstanceActivated))
        {
            // Another instance owns the mutex and has been signalled; do not start a second
            // copy of the hooks, tray icon or overlay.
            Shutdown();
            return;
        }

        try
        {
            StartServices(startMinimized, skipLock);
        }
        catch (Exception ex)
        {
            // Startup failure: most often the hooks could not install (elevation), but it can
            // also be a settings/IO failure. Surface the actual message so the cause is
            // diagnosable rather than always blamed on administrator rights.
            SafeTeardown();
            System.Windows.MessageBox.Show(
                "Input Locker could not start." + Environment.NewLine + Environment.NewLine
                    + ex.Message + Environment.NewLine + Environment.NewLine
                    + "If this is an access error, check that it is running with administrator rights.",
                "Input Locker",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
            return;
        }
    }

    /// <param name="startMinimized">Retained for autostart (<c>--minimized</c>): the tray-only
    /// shell shows no window either way.</param>
    private void StartServices(bool startMinimized, bool skipLock = false)
    {
        _settingsStore = new SettingsStore(SettingsStore.DefaultPath());
        _settings = _settingsStore.Load();

        _hooks = new HookService();
        _hooks.LockHotkey = HotkeyBinding.ParseOrDefault(_settings.LockHotkey, AppSettings.DefaultLockHotkey);
        _hooks.UnlockHotkey = HotkeyBinding.ParseOrDefault(_settings.UnlockHotkey, AppSettings.DefaultUnlockHotkey);

        _cursor = new CursorGuard();

        // Always build the real device control once and wrap it behind a live toggle, so a
        // settings change to "block touchpads" applies from the next lock without rebuilding
        // the engine's collaborator. If creation fails (no SetupAPI / unexpected error), fall
        // back to a no-op so the app still starts and can lock (touchpads just stay enabled).
        IDeviceControl innerDevices;
        try
        {
            innerDevices = DeviceControl.Create();
        }
        catch (Exception)
        {
            innerDevices = new NullDeviceControl();
        }

        var devices = new ToggleableDeviceControl(innerDevices, _settings.TouchpadsEnabled);
        _togglableDevices = devices;

        _engine = new LockerEngine(_hooks, _cursor, devices);

        // Construct the overlay before any lock can happen, then create its HWND once so the
        // first real lock is immediate (no window-creation hitch behind the lock).
        _overlay = new OverlayWindow
        {
            OverlayOpacity = OverlayTint.OpacityFromAlpha(_settings.Alpha),
        };
        _overlay.SetUnlockHint(_settings.UnlockHotkey);
        _overlay.SetWallpaper(_settings.Wallpaper);
        _overlay.Prewarm();

        _tray = new TrayIcon(
            onLock: () => _engine!.Lock(),
            onUnlock: BeginUnlock,
            onSettings: OpenSettings,
            onRecover: Recover,
            onExit: ExitApplication);

        // Hotkey callbacks run on the hook thread; hop to the UI thread before any engine or
        // window work. A disengaged dispatcher (shutdown in progress) is tolerated by
        // BeginInvoke returning Aborted rather than throwing.
        _hooks.LockHotkeyPressed += () => Dispatch(() => _engine?.Lock());
        _hooks.UnlockHotkeyPressed += () => Dispatch(BeginUnlock);

        // Rapid-Esc emergency escape: reaches the same password-gated prompt, so it is a way to
        // get to the unlock dialog (e.g. if the hotkey is unusable), never an auth bypass.
        _hooks.EmergencyUnlockPressed += () => Dispatch(BeginUnlock);

        _engine.StateChanged += OnStateChanged;

        _hooks.Install();

        StartTelemetry();
        StartUpdateCheck();

        // Autostart should land in the tray; a normal launch also stays in the tray (Settings is
        // opened on demand from the tray menu or a second launch). A self-update relaunch
        // passes --no-lock so it does not lock the user out of the app they just updated.
        if (_settings.LockOnLaunch && !skipLock)
        {
            // Defer one turn so the dispatcher and tray are fully up before the first lock.
            Dispatcher.BeginInvoke(
                () => _engine?.Lock(),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    // ---- Update check ------------------------------------------------------

    /// <summary>
    /// Auto-checks GitHub Releases on launch when enabled. A newer build shows a tray balloon
    /// pointing at Settings/About; it never downloads or installs without the user asking.
    /// Off the UI thread, failures silently ignored.
    /// </summary>
    private void StartUpdateCheck()
    {
        if (_settings is null || !_settings.AutoCheckUpdates)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var service = new UpdateService();
                UpdateRelease? release = await service.CheckForUpdateAsync(
                    AppInfo.VersionString(), AppInfo.IsMicrosoftStore()).ConfigureAwait(false);

                if (release is { HasUpdate: true })
                {
                    Dispatch(() => _tray?.ShowBalloon(
                        "Input Locker",
                        $"Update v{release.LatestVersion} is available — open Settings → “!” to install."));
                }
            }
            catch (Exception)
            {
                // Update checking must never disturb the app.
            }
        });
    }

    // ---- Telemetry ---------------------------------------------------------

    /// <summary>
    /// Fires anonymous Aptabase startup analytics when opted in. Runs entirely off the UI thread
    /// with a 3.5 s timeout; every failure (including offline) is swallowed. Never blocks startup.
    /// </summary>
    private void StartTelemetry()
    {
        if (_settings is null || !_settings.TelemetryEnabled)
            return;

        try
        {
            _telemetry = new AptabaseTelemetry(isMicrosoftStore: AppInfo.IsMicrosoftStore());
            string version = AppInfo.VersionString();
            bool alreadyRecorded = _settings.InstallRecorded;

            _ = Task.Run(async () =>
            {
                try
                {
                    bool recorded = await _telemetry.RecordStartupAsync(version, alreadyRecorded).ConfigureAwait(false);
                    if (recorded && !alreadyRecorded)
                    {
                        _settings.InstallRecorded = true;
                        try
                        {
                            _settingsStore?.Save(_settings);
                        }
                        catch (Exception)
                        {
                            // Persisting the one-time flag is best effort.
                        }
                    }
                }
                catch (Exception)
                {
                    // Telemetry must never surface an error.
                }
            });
        }
        catch (Exception)
        {
            // Construction failure (e.g. no network stack) is irrelevant to the app.
        }
    }

    // ---- Lock / unlock flow ------------------------------------------------

    /// <summary>
    /// Password-gated unlock. When a password is configured the engine stays Locked until the
    /// dialog returns a verified password; cancel or a wrong password restores the lock.
    /// </summary>
    private void BeginUnlock()
    {
        if (_engine is null || _settings is null || _hooks is null || _cursor is null)
            return;

        if (_engine.State != LockerState.Locked)
            return;

        if (_passwordDialogOpen)
            return;

        if (!_settings.HasPassword)
        {
            _engine.Unlock();
            return;
        }

        // Keep the desktop swallowed for the whole prompt: input reaches only our own
        // foreground window (the dialog). Turning swallowing off — the previous approach —
        // would let anyone Alt+Tab or click into the desktop and use it while State still read
        // Locked. The cursor is confined to the dialog's rect (not released) so it stays
        // clickable without exposing the rest of the screen.
        _passwordDialogOpen = true;
        bool dialogsOnlyOriginallyOn = _hooks.DialogsOnly;
        _hooks.DialogsOnly = true;

        // Set when the foreground fallback below had to pause swallowing; the finally block
        // re-arms it if the prompt ended still locked.
        bool swallowSuspended = false;
        try
        {
            // The overlay is topmost; leave it up and it can paint over the modal. Hide it for
            // the prompt and re-show it if the user cancels (a verified unlock hides it anyway).
            _overlay?.HideOverlay();

            bool verified = false;
            try
            {
                var dialog = new PasswordDialog(_settings.PasswordHash, _settings.PasswordSalt);

                // Confine the pointer to the dialog as soon as it is on screen. It is clamped
                // again after ShowDialog returns in case the first placement reported zero size.
                dialog.Placed += rect =>
                {
                    _cursor?.ConfineToRect(
                        (int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom);

                    // The dialogs-only pass-through only delivers input while our own window is
                    // foreground. If the OS refused the dialog the foreground, the prompt would be
                    // visible but untypable with every keystroke swallowed. Suspend swallowing for
                    // the rest of the prompt so the user can type (clearing DialogsOnly alone would
                    // not help: with IsSwallowing still set, everything is swallowed). The desktop
                    // becomes usable too — a lesser evil than a permanently untypable prompt. The
                    // finally block re-arms swallowing if the prompt ends still locked.
                    if (!dialog.IsForeground)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            "InputLocker: password dialog did not take the foreground; " +
                            "suspending input swallowing for this prompt.");
                        _hooks.IsSwallowing = false;
                        swallowSuspended = true;
                    }
                };

                dialog.ShowDialog();
                verified = dialog.Verified;

                if (!verified)
                {
                    // Defensive: keep the pointer over the dialog rect even if Loaded never
                    // fired (e.g. the window failed to place), so it cannot roam free.
                    System.Windows.Point origin = dialog.PointToScreen(new System.Windows.Point(0, 0));
                    System.Windows.Point far = dialog.PointToScreen(new System.Windows.Point(dialog.ActualWidth, dialog.ActualHeight));
                    _cursor?.ConfineToRect(
                        (int)origin.X, (int)origin.Y, (int)far.X, (int)far.Y);
                }
            }
            catch (Exception)
            {
                // A dialog failure must fail closed (stay locked), never crash the lock.
                verified = false;
            }

            if (verified)
            {
                // Unlock restores swallowing, devices and cursor itself.
                _engine.Unlock();
            }
            else if (_engine.State == LockerState.Locked)
            {
                // Cancel / wrong password: back to the fully locked presentation. The engine's
                // swallowing was never turned off, so only the dialogs-only passthrough and the
                // visible cursor need undoing.
                _cursor?.Confine();
                _overlay?.ShowLocked();
            }
        }
        finally
        {
            // Restore the mode this prompt found: the normal path turns dialogs-only back off
            // (it was off before), while a foreground fallback that suspended swallowing gets it
            // re-armed here if the engine is still locked (a verified unlock already restored it).
            _hooks.DialogsOnly = dialogsOnlyOriginallyOn;

            if (swallowSuspended && _engine.State == LockerState.Locked)
                _hooks.IsSwallowing = true;

            _passwordDialogOpen = false;
        }
    }

    /// <summary>Tray "Recover": unconditional restore of cursor, devices and swallowing.</summary>
    private void Recover()
    {
        _engine?.ForceReset();
        _tray?.ShowBalloon("Input Locker", "Input restored.");
    }

    /// <summary>
    /// Tray "Settings": show the single settings window, reusing an already-open one rather
    /// than stacking duplicates. The dialog is modeless so the tray stays live (Lock/Unlock)
    /// while it is up; the engine's own state gating makes a lock during editing safe.
    /// </summary>
    private void OpenSettings()
    {
        if (_settingsStore is null || _settings is null || _hooks is null)
            return;

        // The overlay covers the desktop and input is swallowed while locked; a modal-ish
        // settings window would be unreachable, so refuse until the app is unlocked.
        if (_engine?.State != LockerState.Unlocked)
        {
            _tray?.ShowBalloon("Input Locker", "Unlock Input Locker before opening settings.");
            return;
        }

        if (_settingsWindow is not null)
        {
            // Bring the existing window forward instead of opening another one.
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        var window = new SettingsWindow(
            _settingsStore,
            _settings,
            _hooks,
            _overlay,
            setTouchpadsEnabled: enabled =>
            {
                if (_togglableDevices is not null)
                    _togglableDevices.Enabled = enabled;
            })
        {
            // Owned by no visible main window (tray-only shell), so it is shown modeless.
            ShowInTaskbar = false,
        };

        // Clear the reference when it closes so the next open builds a fresh one (and it can
        // be collected). Guard against the reference already having been replaced.
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, window))
                _settingsWindow = null;
        };

        _settingsWindow = window;
        window.Show();
    }

    /// <summary>
    /// Signalled by a second launch: open the settings window (matching a user's intent when
    /// they launch the already-running app). While locked, input is swallowed and the overlay
    /// covers the desktop, so a settings window would be unusable; show a balloon instead.
    /// </summary>
    private void OnSecondInstanceActivated()
    {
        if (_settingsStore is null || _settings is null || _hooks is null)
        {
            _tray?.ShowBalloon("Input Locker", "Input Locker is already running in the tray.");
            return;
        }

        if (_engine?.State != LockerState.Unlocked)
        {
            _tray?.ShowBalloon("Input Locker", "Input Locker is locked. Unlock to change settings.");
            return;
        }

        OpenSettings();
    }

    // ---- State-driven UI ---------------------------------------------------

    private void OnStateChanged(LockerState from, LockerState to)
    {
        // The transition may have been initiated off the UI thread (ForceReset from an
        // exception handler, a tray click's queued work, …): marshal UI updates.
        if (Dispatcher.CheckAccess())
            ApplyState(to);
        else
            Dispatcher.BeginInvoke(() => ApplyState(to));
    }

    private void ApplyState(LockerState state)
    {
        bool locked = state is LockerState.Locking or LockerState.Locked or LockerState.Unlocking;

        // A lock swallows input and raises the overlay over the desktop; a modeless settings
        // window would be stranded (unreachable, but still holding staged edits) behind it.
        // Close it so the user can't be stuck with an invisible window after unlocking.
        if (locked && _settingsWindow is not null)
        {
            try
            {
                _settingsWindow.Close();
            }
            catch (Exception)
            {
                // Closing a window can throw if it is mid-teardown; never break a lock over it.
            }
        }

        if (_tray is not null)
            _tray.SetLocked(locked);

        if (_overlay is not null)
        {
            if (state == LockerState.Locked)
                _overlay.ShowLocked();
            else if (state == LockerState.Unlocked)
                _overlay.HideOverlay();
        }

        PlayAudioCue(state);
    }

    private void PlayAudioCue(LockerState state)
    {
        if (_settings?.AudioFeedback != true)
            return;

        try
        {
            if (state == LockerState.Locked)
                SystemSounds.Asterisk.Play();
            else if (state == LockerState.Unlocked)
                SystemSounds.Beep.Play();
        }
        catch (Exception)
        {
            // Audio is cosmetic; never let it break a transition.
        }
    }

    // ---- Exit / failure safety --------------------------------------------

    private void ExitApplication() => Shutdown();

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        SafeTeardown();
        SingleInstance.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// Restores system state then tears everything down. Idempotent and exception-safe:
    /// called from <see cref="OnExit"/> and from the fatal-exception handlers.
    /// </summary>
    private void SafeTeardown()
    {
        if (Interlocked.Exchange(ref _cleanupStarted, 1) != 0)
            return;

        // 1. Unlock-side restore first: never leave input swallowed or the cursor hidden.
        try
        {
            _engine?.ForceReset();
        }
        catch (Exception)
        {
            // Continue to the hook teardown regardless.
        }

        // 2. Remove the hooks. Uninstall may return with the hook thread still alive on its
        //    2-second timeout (a blocked hook callback); the OS drops the hooks when the
        //    process exits, so no synchronous-teardown assumption is made here.
        try
        {
            _hooks?.Uninstall();
        }
        catch (Exception)
        {
        }

        // 3. Cosmetic teardown last.
        try
        {
            _tray?.Dispose();
        }
        catch (Exception)
        {
        }

        try
        {
            _telemetry?.Dispose();
        }
        catch (Exception)
        {
        }

        _tray = null;
        _overlay = null;
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        // Restore input before the runtime tears the process down. Not marking Handled: the
        // state is unknown after a UI exception, so terminate rather than continue half-live.
        SafeTeardown();
    }

    private void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        // The process is going down; best-effort restore so the desktop is usable at once
        // rather than waiting for the OS to drop the hooks.
        SafeTeardown();
    }

    // ---- Helpers -----------------------------------------------------------

    /// <summary>Queues <paramref name="action"/> on the UI thread; tolerates shutdown.</summary>
    private void Dispatch(Action action)
    {
        System.Windows.Threading.Dispatcher? dispatcher = Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return;

        try
        {
            dispatcher.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // Dispatcher shutting down between the check and the call.
        }
    }

    /// <summary>Device control used when touchpad blocking is disabled: nothing to do.</summary>
    private sealed class NullDeviceControl : IDeviceControl
    {
        public IReadOnlyList<string> DisableTouchpads() => Array.Empty<string>();

        public void Enable(IReadOnlyList<string> instanceIds)
        {
        }
    }
}
