using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using InputLocker.Core.Interop;
using static InputLocker.Core.Hooks.HotkeyBinding;

namespace InputLocker.Core.Hooks;

/// <summary>
/// Abstraction over the input hook so downstream components (the engine and the UI host) can
/// toggle swallowing without depending on the concrete <see cref="HookService"/>.
/// </summary>
public interface IHookSink
{
    /// <summary>When true, the low-level hooks swallow keyboard and mouse input.</summary>
    bool IsSwallowing { get; set; }

    /// <summary>
    /// When true (and <see cref="IsSwallowing"/> is also true), input is passed through only
    /// while the foreground window belongs to this process — enough to type into a password
    /// dialog while every other window's input (including Win/Alt+Tab and clicks elsewhere)
    /// stays swallowed. False restores ordinary swallowing.
    /// </summary>
    bool DialogsOnly { get; set; }
}

/// <summary>
/// Installs the low-level keyboard and mouse hooks (WH_KEYBOARD_LL / WH_MOUSE_LL) on a
/// dedicated STA message-loop thread and evaluates the lock/unlock hotkeys inside the
/// hook filter.
/// </summary>
/// <remarks>
/// Callbacks are raised on the hook thread; hosts must marshal to their UI dispatcher.
/// The bindings default to <c>default(HotkeyBinding)</c>, which matches no event, so an
/// unconfigured service neither swallows input nor raises hotkey events.
/// </remarks>
public sealed class HookService : IHookSink, IDisposable
{
    private const int WM_QUIT = 0x0012;
    private const int JoinTimeoutSeconds = 2;

    // A non-zero return from a low-level hook swallows the event; returning
    // CallNextHookEx's result lets it through to the next hook / target window.
    private static readonly IntPtr Swallow = new(1);

    private readonly object _gate = new();

    // Held-input state is touched from both the hook thread and the IsSwallowing setter
    // (UI thread), so guard it. The lock is held only for set copies/updates, never while
    // raising callbacks, to avoid stalling the hook thread behind a host handler.
    private readonly object _stateLock = new();

    // Virtual keys currently held. Low-level hooks report left/right-specific VKs
    // (0xA2 / 0xA3, …) which is what HotkeyBinding.Matches expects.
    private readonly HashSet<int> _activeKeys = new();

    // Mouse buttons currently held, keyed by the WM_*BUTTONDOWN code that opened them.
    private readonly HashSet<int> _activeButtons = new();

    // Input that was physically held at the instant swallowing began. Its eventual key-up /
    // button-up must be delivered even while swallowing, or the OS latches it (a stale Win
    // key-down or held mouse button after unlock). Entries are consumed as they are released.
    private HashSet<int> _heldAtLockKeys = new();
    private HashSet<int> _heldAtLockButtons = new();

    private readonly NativeMethods.LowLevelProc _keyboardProc;
    private readonly NativeMethods.LowLevelProc _mouseProc;

    private Thread? _thread;
    private volatile uint _messageThreadId;

    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private volatile bool _installed;
    private volatile bool _isSwallowing;
    private volatile bool _dialogsOnly;

    // Cached once: the process whose windows count as "ours" during a dialogs-only pass-through.
    private static readonly int OurProcessId = Environment.ProcessId;

    // Set when the unlock hotkey fires: the remaining events of that key sequence are passed
    // through untouched (never swallowed) until the unlock combination is released. Without
    // this the OS would see the unlock key/its modifiers go down but swallowed on key-up,
    // leaving a stuck modifier latched system-wide.
    private volatile bool _suppressSwallow;

    // Emergency-escape tap timing. Owned solely by the hook thread (the only caller of
    // HandleKeyDown), so it needs no lock.
    private readonly EmergencyUnlockTapCounter _emergencyTaps = new();

    // Base key of the lock hotkey whose key-down was just swallowed (0 when none). Its matching
    // key-up must also be swallowed, so the lock key never reaches the focused application even
    // before swallowing settles (the engine flips IsSwallowing on a dispatcher hop). Guarded by
    // _stateLock: written on the hook thread, read there and in the IsSwallowing setter.
    private int _pendingLockHotkeyKeyUp;

    public HookService()
    {
        // The OS invokes these from native code while the pump runs; keep them rooted for the
        // lifetime of the service so they cannot be collected mid-callback.
        _keyboardProc = KeyboardProc;
        _mouseProc = MouseProc;
    }

    // ---- Public surface ---------------------------------------------------

    /// <summary>True while the hooks are installed on a running message thread.</summary>
    public bool IsInstalled => _installed;

    /// <summary>When true, keyboard and mouse input is swallowed.</summary>
    public bool IsSwallowing
    {
        get => _isSwallowing;
        set
        {
            lock (_stateLock)
            {
                _isSwallowing = value;
                if (value)
                {
                    // Latch the keys/buttons physically held right now so their eventual
                    // key-up/button-up is passed through even though input is now swallowed.
                    _heldAtLockKeys = SnapshotIds(_activeKeys);
                    _heldAtLockButtons = SnapshotIds(_activeButtons);
                }
                else
                {
                    // Any real state change ends the post-unlock pass-through window.
                    _suppressSwallow = false;
                    _heldAtLockKeys.Clear();
                    _heldAtLockButtons.Clear();

                    // A lock-hotkey key-down still awaiting its key-up belongs to the previous
                    // lock cycle; a new session must not swallow an unrelated key-up that later
                    // happens to reuse the same virtual-key code.
                    _pendingLockHotkeyKeyUp = 0;

                    // A half-finished rapid-Esc run must not carry over to the next lock.
                    _emergencyTaps.Reset();
                }
            }
        }
    }

    /// <summary>
    /// When true (with <see cref="IsSwallowing"/>), input passes through only while the
    /// foreground window belongs to this process. Used to keep the password prompt usable
    /// without unlocking the desktop.
    /// </summary>
    public bool DialogsOnly
    {
        get => _dialogsOnly;
        set => _dialogsOnly = value;
    }

    /// <summary>Hotkey that locks (fires only while not swallowing), e.g. <c>F11</c>.</summary>
    public HotkeyBinding LockHotkey { get; set; }

    /// <summary>Hotkey that unlocks (fires while swallowing).</summary>
    public HotkeyBinding UnlockHotkey { get; set; }

    /// <summary>Raised from the hook thread when <see cref="LockHotkey"/> matches.</summary>
    public event Action? LockHotkeyPressed;

    /// <summary>Raised from the hook thread when <see cref="UnlockHotkey"/> matches.</summary>
    public event Action? UnlockHotkeyPressed;

    /// <summary>
    /// Number of rapid consecutive Esc taps that raises <see cref="EmergencyUnlockPressed"/>
    /// while swallowing. A value of 0 or less disables the sequence. Default 4.
    /// </summary>
    public int EmergencyUnlockTapCount { get; set; } = 4;

    /// <summary>
    /// Maximum gap (milliseconds) between consecutive Esc taps for them to count as one
    /// sequence. A longer pause — or any other key press — restarts the count. Default 1500.
    /// </summary>
    public int EmergencyUnlockWindowMs { get; set; } = 1500;

    /// <summary>
    /// Raised from the hook thread when the rapid-Esc emergency sequence completes. Routed by
    /// the host through the same password gate as the unlock hotkey, so it is a way to reach the
    /// prompt — not an authentication bypass.
    /// </summary>
    public event Action? EmergencyUnlockPressed;

    /// <summary>
    /// Starts the STA message thread and installs both low-level hooks. Idempotent.
    /// Throws <see cref="Win32Exception"/> if a hook cannot be installed.
    /// </summary>
    public void Install()
    {
        lock (_gate)
        {
            if (_installed)
                return;

            var ready = new ManualResetEventSlim(false);
            int installError = 0;

            _thread = new Thread(() =>
            {
                _messageThreadId = NativeMethods.GetCurrentThreadId();
                installError = RunHookThread(ready);
                _messageThreadId = 0;
            })
            {
                IsBackground = true,
                Name = "InputLocker.HookThread",
            };
            _thread.SetApartmentState(ApartmentState.STA);

            try
            {
                _thread.Start();

                // Surface a wedged or failing hook install as a diagnosable exception rather
                // than blocking the caller forever.
                if (!ready.Wait(TimeSpan.FromSeconds(10)))
                    throw new Win32Exception("Timed out waiting for the hook thread to start.");

                if (!_installed)
                {
                    throw installError != 0
                        ? new Win32Exception(installError)
                        : new Win32Exception("Failed to install low-level input hooks.");
                }
            }
            catch
            {
                PostQuitAndJoin();
                throw;
            }
        }
    }

    /// <summary>Uninstalls the hooks and stops the message thread. Safe when idle.</summary>
    public void Uninstall()
    {
        lock (_gate)
        {
            PostQuitAndJoin();
        }
    }

    public void Dispose() => Uninstall();

    // ---- Thread lifecycle -------------------------------------------------

    private int RunHookThread(ManualResetEventSlim ready)
    {
        IntPtr hMod = NativeMethods.GetModuleHandle(null);

        _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, hMod, 0);
        if (_keyboardHook == IntPtr.Zero)
        {
            ready.Set();
            return Marshal.GetLastWin32Error();
        }

        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, hMod, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            NativeMethods.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
            ready.Set();
            return error;
        }

        _installed = true;
        ready.Set();

        try
        {
            // Uninstall posts WM_QUIT to this thread, at which point GetMessage returns 0.
            while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessage(ref msg);
            }
        }
        finally
        {
            if (_mouseHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            if (_keyboardHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }

            _installed = false;
        }

        return 0;
    }

    private void PostQuitAndJoin()
    {
        var thread = _thread;
        if (thread is null)
            return;

        uint tid = _messageThreadId;

        // Called from a hotkey handler running on the hook thread: joining ourselves would
        // deadlock. Ask our own pump to quit; the loop exits and its finally unhooks once this
        // callback returns.
        if (Thread.CurrentThread == thread)
        {
            if (tid != 0)
                NativeMethods.PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        if (thread.IsAlive && tid != 0)
            NativeMethods.PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);

        // Bounded join: a host handler that synchronously blocks the hook thread (e.g.
        // Dispatcher.Invoke) must not deadlock Uninstall. If it times out, leave state intact so
        // a later Uninstall retries and the thread's own finally still unhooks when it next pumps.
        if (!thread.Join(TimeSpan.FromSeconds(JoinTimeoutSeconds)) && thread.IsAlive)
            return;

        _thread = null;
        _installed = false;
        _suppressSwallow = false;
        _dialogsOnly = false;
        lock (_stateLock)
        {
            _activeKeys.Clear();
            _activeButtons.Clear();
            _heldAtLockKeys.Clear();
            _heldAtLockButtons.Clear();
            _emergencyTaps.Reset();
        }
        // Leave _isSwallowing untouched: lock state is owned by the caller, not install state.
    }

    // ---- Hook callbacks ---------------------------------------------------

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int message = unchecked((int)(long)wParam);
                var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                int vk = (int)info.vkCode;

                switch (message)
                {
                    case WM_KEYDOWN:
                    case WM_SYSKEYDOWN:
                        return HandleKeyDown(vk);

                    case WM_KEYUP:
                    case WM_SYSKEYUP:
                        return HandleKeyUp(vk);
                }
            }
        }
        catch (Exception)
        {
            // A hook callback must never throw across the native boundary.
        }

        return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr HandleKeyDown(int vk)
    {
        HashSet<int>? active = null;
        IntPtr? repeatResult = null;
        bool emergency = false;

        lock (_stateLock)
        {
            // Auto-repeat adds nothing; report it so a held key never re-fires a hotkey
            // (holding F11 would otherwise lock/unlock in a loop).
            bool isAutoRepeat = !_activeKeys.Add(vk);

            // Emergency escape: every Esc keydown while swallowing (auto-repeat included)
            // advances the rapid-tap run; any other key restarts it. The event is raised outside
            // the lock below. The post-unlock pass-through window is excluded: its whole point is
            // to let the unlock sequence's events reach the OS, and counting Esc there could open
            // the prompt only for a still-held Esc to close it again.
            emergency = _isSwallowing && !_suppressSwallow && TrackEmergencyTapLocked(vk);

            if (isAutoRepeat)
            {
                // A held lock hotkey's auto-repeat key-downs are hidden too, so the focused app
                // never sees the key at all (the first non-repeat key-down was swallowed).
                if (!_isSwallowing)
                    repeatResult = IsPendingLockKeyUp(_pendingLockHotkeyKeyUp, vk)
                        ? Swallow
                        : PassKeyboard();

                // The system-shortcut filter runs before any pass decision: a held Win key (or
                // Alt held into an auto-repeating Tab/Esc/F4) stays swallowed even inside the
                // post-unlock pass window or a dialogs-only prompt.
                else if ((_suppressSwallow || (_dialogsOnly && OwnProcessForeground()))
                         && !IsSystemShortcut(vk, _activeKeys))
                    repeatResult = PassKeyboard();

                else
                    repeatResult = Swallow;
            }
            else
            {
                // Evaluate hotkeys against a stable copy, outside the lock.
                active = new HashSet<int>(_activeKeys);
            }
        }

        if (emergency)
            Raise(EmergencyUnlockPressed);

        if (repeatResult.HasValue)
            return repeatResult.Value;

        // Only the non-auto-repeat path reaches here, and that path always builds the copy.
        HashSet<int> activeKeys = active!;

        // Post-unlock pass-through window: let the remaining keys of the sequence through
        // without evaluating hotkeys (prevents a second UnlockHotkeyPressed on auto-repeat).
        // The system-shortcut filter still runs first: switching keys must stay swallowed even
        // inside this window, or a quick Alt+Tab/Esc right after unlocking could reach the OS.
        if (_suppressSwallow)
            return IsSystemShortcut(vk, activeKeys) ? Swallow : PassKeyboard();

        // Dialogs-only pass-through: while a password prompt is up, our own foreground window
        // gets input; everything else stays swallowed. Handled before the hotkey branch so a
        // keystroke typed into the prompt can never fire the unlock hotkey again, and system
        // switching shortcuts (Win, Alt+Tab/Esc, Ctrl+Esc, Alt+F4) stay swallowed even while
        // the prompt is in front so the user cannot leave the prompt via the keyboard.
        if (ShouldPassToOwnForeground(_isSwallowing, _dialogsOnly, OwnProcessForeground()))
            return IsSystemShortcut(vk, activeKeys) ? Swallow : PassKeyboard();

        if (_isSwallowing)
        {
            if (UnlockHotkey.Matches(vk, activeKeys))
            {
                Raise(UnlockHotkeyPressed);

                // Open the pass-through window so every following event of this sequence
                // (in particular the key-ups) reaches the OS. Swallowing those key-ups is what
                // would latch a modifier system-wide. The triggering key-down itself is still
                // swallowed (the base key is hidden from the locked app), which is harmless
                // because its key-up is delivered.
                _suppressSwallow = true;
                return Swallow;
            }

            // Locked and nothing matched: swallow.
            return Swallow;
        }

        // Not swallowing: the lock hotkey (e.g. F11) has to fire so it can lock. Swallowing
        // itself begins only when the engine flips IsSwallowing asynchronously, so without the
        // explicit handling below the lock key would leak to the focused app — on a staging PC
        // F11 could toggle a media player's fullscreen. Swallow only the base key's key-down
        // (and, in HandleKeyUp, its matching key-up); modifier events still pass through so a
        // held Ctrl/Alt/Shift cannot latch.
        HotkeyBinding lockHotkey = LockHotkey;
        if (!lockHotkey.Equals(default) && lockHotkey.Matches(vk, activeKeys))
        {
            Raise(LockHotkeyPressed);

            if (IsLockHotkeyBaseKey(vk, lockHotkey))
            {
                lock (_stateLock)
                    _pendingLockHotkeyKeyUp = vk;
                return Swallow;
            }
        }

        return PassKeyboard();
    }

    private IntPtr HandleKeyUp(int vk)
    {
        bool heldAtLock;
        bool unlockHeld;
        bool swallowLockKeyUp;
        lock (_stateLock)
        {
            _activeKeys.Remove(vk);
            heldAtLock = ReleaseHeldAtLock(_heldAtLockKeys, vk);

            // The lock hotkey's key-down was hidden from the focused app; hide its matching
            // key-up too. This must win over heldAtLock: the lock key is normally still held
            // when swallowing begins, so it is in the lock-time snapshot, yet its key-up must
            // not reach the app either.
            swallowLockKeyUp = IsPendingLockKeyUp(_pendingLockHotkeyKeyUp, vk);
            if (swallowLockKeyUp)
                _pendingLockHotkeyKeyUp = 0;

            unlockHeld = AnyUnlockKeyHeldLocked();
        }

        if (swallowLockKeyUp)
            return Swallow;

        // During the pass-through window, let key-ups flow. Once no unlock-sequence key
        // remains held, close the window and resume normal swallowing.
        if (_suppressSwallow)
        {
            if (!unlockHeld)
                _suppressSwallow = false;

            return PassKeyboard();
        }

        // A key that was down when locking started: its key-up must reach the OS or it latches.
        if (heldAtLock)
            return PassKeyboard();

        // Belt-and-braces: never swallow a Win key-up; a latched Win key is especially nasty.
        if (vk is VK_LWIN or VK_RWIN)
            return PassKeyboard();

        // Never swallow a key-up for the unlock key or one of its required modifiers, even if
        // the pass-through window was not active.
        if (_isSwallowing && IsUnlockBindingKey(vk))
            return PassKeyboard();

        // Dialogs-only pass-through (key-ups): the prompt must see its own key releases.
        if (ShouldPassToOwnForeground(_isSwallowing, _dialogsOnly, OwnProcessForeground()))
            return PassKeyboard();

        return _isSwallowing ? Swallow : PassKeyboard();
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int message = unchecked((int)(long)wParam);

                if (IsButtonDown(message))
                {
                    lock (_stateLock)
                        _activeButtons.Add(message);
                }
                else if (IsButtonUp(message))
                {
                    int id = ButtonIdOf(message);
                    bool heldAtLock;
                    lock (_stateLock)
                    {
                        _activeButtons.Remove(id);
                        heldAtLock = ReleaseHeldAtLock(_heldAtLockButtons, id);
                    }

                    // Button was down when locking started: deliver its up or it latches.
                    if (heldAtLock)
                        return PassMouse(nCode, wParam, lParam);
                }

                if (_isSwallowing && !_suppressSwallow)
                {
                    // Dialogs-only pass-through: clicks inside our own prompt reach it; clicks
                    // anywhere else (and all movement) stay swallowed and cannot activate
                    // another window.
                    if (ShouldPassToOwnForeground(
                            _isSwallowing, _dialogsOnly, OwnProcessForeground()))
                        return PassMouse(nCode, wParam, lParam);

                    return Swallow;
                }
            }
        }
        catch (Exception)
        {
            // Never throw across the native boundary.
        }

        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    // ---- Helpers ----------------------------------------------------------

    /// <summary>
    /// Pure decision for the dialogs-only pass-through: pass input to our own foreground
    /// window only while swallowing and in dialogs-only mode. Extracted so the condition is
    /// testable without a live hook or HWND.
    /// </summary>
    internal static bool ShouldPassToOwnForeground(bool swallowing, bool dialogsOnly, bool ownForeground)
        => swallowing && dialogsOnly && ownForeground;

    /// <summary>
    /// True for keyboard shortcuts that switch away from or close the active window: the Win
    /// key, Alt+Tab, Ctrl+Tab, Alt+Esc, Ctrl+Esc and Alt+F4. Used only in dialogs-only mode to
    /// keep the desktop unreachable while the password prompt is foreground. Pure so it can be
    /// tested without a live hook.
    /// </summary>
    internal static bool IsSystemShortcut(int vk, IReadOnlySet<int> activeKeys)
    {
        ArgumentNullException.ThrowIfNull(activeKeys);

        if (vk is VK_LWIN or VK_RWIN or VK_CONTROL or VK_LCONTROL or VK_RCONTROL
            or VK_MENU or VK_LMENU or VK_RMENU)
        {
            // Allow the modifier keys themselves (their key-ups must not latch); only the Win
            // key is a switch trigger on its own.
            return vk is VK_LWIN or VK_RWIN;
        }

        bool alt = activeKeys.Contains(VK_MENU) || activeKeys.Contains(VK_LMENU) || activeKeys.Contains(VK_RMENU);
        bool ctrl = activeKeys.Contains(VK_CONTROL) || activeKeys.Contains(VK_LCONTROL) || activeKeys.Contains(VK_RCONTROL);

        return vk switch
        {
            VK_TAB => alt || ctrl,
            VK_ESCAPE => alt || ctrl,
            VK_F4 => alt,
            _ => false,
        };
    }

    // Virtual-key codes used only by the system-shortcut filter above.
    private const int VK_TAB = 0x09;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_F4 = 0x73;

    /// <summary>True when the active foreground window belongs to this process.</summary>
    private static bool OwnProcessForeground()
    {
        IntPtr foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;

        NativeMethods.GetWindowThreadProcessId(foreground, out uint pid);
        return pid == (uint)OurProcessId;
    }

    /// <summary>Frozen copy of a held-input set (snapshot at lock time).</summary>
    internal static HashSet<int> SnapshotIds(HashSet<int> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new HashSet<int>(source);
    }

    /// <summary>True if <paramref name="id"/> was held when locking; consumes it from the snapshot.</summary>
    internal static bool ReleaseHeldAtLock(HashSet<int> heldAtLock, int id)
    {
        ArgumentNullException.ThrowIfNull(heldAtLock);
        return heldAtLock.Remove(id);
    }

    /// <summary>
    /// True when <paramref name="vk"/> is the base (non-modifier/asymmetric) key of the lock
    /// hotkey — the only key whose key-down and key-up are hidden from the focused app.
    /// Modifiers-only bindings (Vk 0) have no base key and nothing is hidden.
    /// </summary>
    internal static bool IsLockHotkeyBaseKey(int vk, HotkeyBinding lockHotkey)
        => lockHotkey.Vk != 0 && vk == lockHotkey.Vk;

    /// <summary>
    /// True when <paramref name="vk"/> is the key whose key-down was swallowed for the lock
    /// hotkey and whose key-up must therefore also be swallowed. Pure so the pair rule is
    /// testable without a live hook.
    /// </summary>
    internal static bool IsPendingLockKeyUp(int pendingLockKey, int vk)
        => pendingLockKey != 0 && pendingLockKey == vk;

    // Assumes _stateLock is held and _isSwallowing is true.
    private bool TrackEmergencyTapLocked(int vk)
    {
        if (vk == VK_ESCAPE)
        {
            return _emergencyTaps.RegisterTap(
                Environment.TickCount64, EmergencyUnlockWindowMs, EmergencyUnlockTapCount);
        }

        // Any non-Esc key interrupts a rapid-Esc run.
        _emergencyTaps.Reset();
        return false;
    }

    // Assumes _stateLock is held.
    private bool AnyUnlockKeyHeldLocked()
    {
        foreach (int held in _activeKeys)
        {
            if (IsUnlockBindingKey(held))
                return true;
        }
        return false;
    }

    /// <summary>True if <paramref name="vk"/> is the unlock base key or a modifier it requires.</summary>
    private bool IsUnlockBindingKey(int vk)
    {
        if (UnlockHotkey.Vk != 0 && vk == UnlockHotkey.Vk)
            return true;

        return vk switch
        {
            VK_CONTROL or VK_LCONTROL or VK_RCONTROL => UnlockHotkey.Ctrl,
            VK_SHIFT or VK_LSHIFT or VK_RSHIFT => UnlockHotkey.Shift,
            VK_MENU or VK_LMENU or VK_RMENU => UnlockHotkey.Alt,
            VK_LWIN or VK_RWIN => UnlockHotkey.Win,
            _ => false,
        };
    }

    private static bool IsButtonDown(int message) => message is
        NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN or
        NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_XBUTTONDOWN;

    private static bool IsButtonUp(int message) => message is
        NativeMethods.WM_LBUTTONUP or NativeMethods.WM_RBUTTONUP or
        NativeMethods.WM_MBUTTONUP or NativeMethods.WM_XBUTTONUP;

    /// <summary>Maps a button-up message to the id (button-down code) used to track it.</summary>
    private static int ButtonIdOf(int upMessage) => upMessage switch
    {
        NativeMethods.WM_LBUTTONUP => NativeMethods.WM_LBUTTONDOWN,
        NativeMethods.WM_RBUTTONUP => NativeMethods.WM_RBUTTONDOWN,
        NativeMethods.WM_MBUTTONUP => NativeMethods.WM_MBUTTONDOWN,
        NativeMethods.WM_XBUTTONUP => NativeMethods.WM_XBUTTONDOWN,
        _ => upMessage,
    };

    private IntPtr PassKeyboard() =>
        NativeMethods.CallNextHookEx(_keyboardHook, 0, IntPtr.Zero, IntPtr.Zero);

    private IntPtr PassMouse(int nCode, IntPtr wParam, IntPtr lParam) =>
        NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);

    private static void Raise(Action? handler)
    {
        if (handler is null)
            return;

        try
        {
            handler();
        }
        catch (Exception)
        {
            // A host handler must not take down the hook thread.
        }
    }
}
