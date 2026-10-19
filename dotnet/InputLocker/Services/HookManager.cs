using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Input;
using InputLocker.Native;

namespace InputLocker.Services;

public class HookManager : IDisposable
{
    private IntPtr _keyboardHookHandle = IntPtr.Zero;
    private IntPtr _mouseHookHandle = IntPtr.Zero;

    private readonly NativeMethods.LowLevelProc _keyboardProc;
    private readonly NativeMethods.LowLevelProc _mouseProc;

    public bool IsSwallowing { get; set; } = false;

    // Hotkey triggers
    public event Action? UnlockRequested;
    public event Action? LockRequested;

    // Track active modifier keys
    private bool _ctrlDown;
    private bool _altDown;
    private bool _shiftDown;

    public HookManager()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public void InstallHooks()
    {
        if (_keyboardHookHandle != IntPtr.Zero || _mouseHookHandle != IntPtr.Zero)
            return;

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);

        _keyboardHookHandle = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _keyboardProc,
            moduleHandle,
            0
        );

        _mouseHookHandle = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_MOUSE_LL,
            _mouseProc,
            moduleHandle,
            0
        );
    }

    public void UninstallHooks()
    {
        if (_keyboardHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHookHandle);
            _keyboardHookHandle = IntPtr.Zero;
        }

        if (_mouseHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHookHandle);
            _mouseHookHandle = IntPtr.Zero;
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var hookStruct = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            bool isKeyDown = (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN);
            bool isKeyUp = (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP);
            uint vk = hookStruct.vkCode;

            // Track modifiers
            if (vk == 0xA2 || vk == 0xA3 || vk == 0x11) _ctrlDown = isKeyDown;   // Ctrl
            if (vk == 0xA4 || vk == 0xA5 || vk == 0x12) _altDown = isKeyDown;    // Alt
            if (vk == 0xA0 || vk == 0xA1 || vk == 0x10) _shiftDown = isKeyDown;  // Shift

            // F11: Quick Toggle / Lock hotkey
            if (isKeyDown && vk == 0x7A) // VK_F11
            {
                if (!IsSwallowing)
                {
                    LockRequested?.Invoke();
                    return (IntPtr)1; // swallow the trigger key
                }
            }

            // Ctrl + Alt + Shift + U: Default unlock hotkey
            if (isKeyDown && vk == 0x55) // 'U'
            {
                if (_ctrlDown && _altDown && _shiftDown)
                {
                    UnlockRequested?.Invoke();
                    return (IntPtr)1; // swallow the trigger key
                }
            }

            // If locker is engaged, swallow all other input keys
            if (IsSwallowing)
            {
                return (IntPtr)1;
            }
        }

        return NativeMethods.CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsSwallowing)
        {
            // Swallow all clicks, wheel, and moves when locked
            return (IntPtr)1;
        }

        return NativeMethods.CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        UninstallHooks();
        GC.SuppressFinalize(this);
    }
}
