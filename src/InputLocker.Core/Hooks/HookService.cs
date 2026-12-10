using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using InputLocker.Core.Interop;
using static InputLocker.Core.Hooks.HotkeyBinding;

namespace InputLocker.Core.Hooks;

/// <summary>
/// Abstraction over the input hook so downstream components (from Task 5 onward) can toggle
/// swallowing without depending on the concrete <see cref="HookService"/>.
/// </summary>
public interface IHookSink
{
    /// <summary>When true, the low-level hooks swallow keyboard and mouse input.</summary>
    bool IsSwallowing { get; set; }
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

    // A non-zero return from a low-level hook swallows the event; returning
    // CallNextHookEx's result lets it through to the next hook / target window.
    private static readonly IntPtr Swallow = new(1);

    private readonly object _gate = new();

    // Virtual keys currently held, updated on the hook thread only. Low-level hooks report
    // left/right-specific VKs (0xA2 / 0xA3, …) which is what HotkeyBinding.Matches expects.
    private readonly HashSet<int> _activeKeys = new();

    private readonly NativeMethods.LowLevelProc _keyboardProc;
    private readonly NativeMethods.LowLevelProc _mouseProc;

    private Thread? _thread;
    private volatile uint _messageThreadId;

    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private volatile bool _installed;
    private volatile bool _isSwallowing;

    // Set when the unlock hotkey fires: the remaining events of that key sequence are passed
    // through untouched (never swallowed) until the unlock combination is released. Without
    // this the OS would see the unlock key/its modifiers go down but swallowed on key-up,
    // leaving a stuck modifier latched system-wide.
    private volatile bool _suppressSwallow;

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
            _isSwallowing = value;
            // Any real state change ends the post-unlock pass-through window.
            if (!value)
                _suppressSwallow = false;
        }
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
        if (thread is not null)
        {
            uint tid = _messageThreadId;
            if (thread.IsAlive && tid != 0)
                NativeMethods.PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);

            thread.Join();
        }

        _thread = null;
        _installed = false;
        _suppressSwallow = false;
        _activeKeys.Clear();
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
        // Auto-repeat: this key is already held, so re-reporting it must not fire a hotkey
        // again (holding F11 would otherwise lock/unlock in a loop). Still honour swallowing.
        if (!_activeKeys.Add(vk))
        {
            return _isSwallowing && !_suppressSwallow
                ? Swallow
                : NativeMethods.CallNextHookEx(_keyboardHook, 0, IntPtr.Zero, IntPtr.Zero);
        }

        // Post-unlock pass-through window: let the remaining keys of the sequence through
        // without evaluating hotkeys (prevents a second UnlockHotkeyPressed on auto-repeat).
        if (_suppressSwallow)
            return NativeMethods.CallNextHookEx(_keyboardHook, 0, IntPtr.Zero, IntPtr.Zero);

        if (_isSwallowing)
        {
            if (UnlockHotkey.Matches(vk, _activeKeys))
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
        // itself begins only when the engine flips IsSwallowing, so the triggering sequence
        // is passed through (no stuck modifier).
        if (!LockHotkey.Equals(default) && LockHotkey.Matches(vk, _activeKeys))
            Raise(LockHotkeyPressed);

        return NativeMethods.CallNextHookEx(_keyboardHook, 0, IntPtr.Zero, IntPtr.Zero);
    }

    private IntPtr HandleKeyUp(int vk)
    {
        _activeKeys.Remove(vk);

        // During the pass-through window, let key-ups flow. Once no unlock-sequence key
        // remains held, close the window and resume normal swallowing.
        if (_suppressSwallow)
        {
            if (!AnyUnlockKeyHeld())
                _suppressSwallow = false;

            return NativeMethods.CallNextHookEx(_keyboardHook, 0, IntPtr.Zero, IntPtr.Zero);
        }

        // Belt-and-braces: never swallow a key-up for the unlock key or one of its required
        // modifiers, even if the pass-through window was not active.
        if (_isSwallowing && IsUnlockBindingKey(vk))
            return NativeMethods.CallNextHookEx(_keyboardHook, 0, IntPtr.Zero, IntPtr.Zero);

        return _isSwallowing
            ? Swallow
            : NativeMethods.CallNextHookEx(_keyboardHook, 0, IntPtr.Zero, IntPtr.Zero);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && _isSwallowing && !_suppressSwallow)
                return Swallow;
        }
        catch (Exception)
        {
            // Never throw across the native boundary.
        }

        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    // ---- Helpers ----------------------------------------------------------

    private bool AnyUnlockKeyHeld()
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
