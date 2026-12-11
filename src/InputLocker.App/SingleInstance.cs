using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;

namespace InputLocker.App;

/// <summary>
/// Enforces a single running instance and forwards a second launch to the first one.
/// </summary>
/// <remarks>
/// <para>
/// The gate is a named mutex in the <c>Global\</c> namespace, so it is shared by every elevated
/// session (the app runs elevated; a per-session mutex would let a second elevated copy past a
/// first one). Ownership is taken with <c>WaitOne(0)</c> rather than
/// <c>new Mutex(true, …)</c> so a mutex left behind by a crashed previous instance
/// (signalled as abandoned) is reclaimed instead of locking the user out of their own app.
/// </para>
/// <para>
/// The first instance hosts a hidden message-only window with a fixed title. A second
/// instance locates it (through <c>FindWindowEx</c> with the <c>HWND_MESSAGE</c> parent —
/// plain <c>FindWindow</c> does not search message-only windows) and posts
/// <see cref="ActivateMessage"/>. The second instance then exits without building any of the
/// app's services.
/// </para>
/// </remarks>
internal static class SingleInstance
{
    private const string MutexName = @"Global\InputLocker.SingleInstance";

    /// <summary>Title of the hidden message-only window the first instance registers.</summary>
    private const string SignalWindowTitle = "InputLocker.SingleInstance.Signal";

    /// <summary>Custom window message a second instance posts to ask the first to surface.</summary>
    private const int ActivateMessage = 0x8000 + 1; // WM_APP + 1

    private static readonly IntPtr HwndMessage = new(-3);

    // Held for the process lifetime. The OS releases the mutex when the process exits; it is
    // never disposed while the app is running.
    private static Mutex? _mutex;
    private static HwndSource? _signalSource;
    private static Action? _onActivateRequested;

    /// <summary>
    /// Attempts to become the single running instance.
    /// </summary>
    /// <param name="onActivateRequested">
    /// Invoked on the UI thread when a second launch asks this instance to surface. May be null.
    /// </param>
    /// <returns>
    /// True if this process is the first instance (the caller should continue starting up);
    /// false if another instance owns the mutex (the caller should call <c>Shutdown()</c>).
    /// </returns>
    public static bool Acquire(Action? onActivateRequested)
    {
        var mutex = new Mutex(initiallyOwned: false, MutexName, out _);

        bool owned;
        try
        {
            owned = mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner died without releasing it; the mutex is ours now.
            owned = true;
        }

        if (!owned)
        {
            // Another instance holds it. Hand off and report that we must not start.
            SignalExistingInstance();
            mutex.Dispose();
            return false;
        }

        _mutex = mutex;
        _onActivateRequested = onActivateRequested;
        CreateSignalWindow();
        return true;
    }

    /// <summary>Posts the activation message to a running first instance, if one is found.</summary>
    private static void SignalExistingInstance()
    {
        IntPtr hwnd = NativeMethods.FindWindowEx(HwndMessage, IntPtr.Zero, null, SignalWindowTitle);
        if (hwnd == IntPtr.Zero)
            return;

        NativeMethods.PostMessage(hwnd, ActivateMessage, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Creates a message-only window owned by the calling (UI) thread whose only job is to
    /// receive <see cref="ActivateMessage"/> from later instances.
    /// </summary>
    private static void CreateSignalWindow()
    {
        var parameters = new HwndSourceParameters(SignalWindowTitle)
        {
            // HWND_MESSAGE parent: the window is invisible, never activated, and absent from
            // the taskbar and Alt+Tab. FindWindowEx(HWND_MESSAGE, …) still locates it.
            ParentWindow = HwndMessage,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        };

        try
        {
            _signalSource = new HwndSource(parameters);
            _signalSource.AddHook(SignalWindowProc);
        }
        catch
        {
            // The gate (mutex) already works; a missing signal window only costs the
            // "second launch raises the first" convenience, so keep starting.
            _signalSource = null;
        }
    }

    private static IntPtr SignalWindowProc(
        IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == ActivateMessage)
        {
            handled = true;

            // This hook already runs on the UI thread; BeginInvoke keeps the work off the
            // window-proc call and is a no-op once the dispatcher has shut down.
            if (_onActivateRequested is { } callback)
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(callback);
        }

        return IntPtr.Zero;
    }

    /// <summary>Releases the signal window. The mutex is released by process exit.</summary>
    public static void Dispose()
    {
        _signalSource?.RemoveHook(SignalWindowProc);
        _signalSource?.Dispose();
        _signalSource = null;
        _onActivateRequested = null;
    }

    // Local P/Invokes for the two user32 entry points the Core surface does not cover.
    private static class NativeMethods
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindWindowEx(
            IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }
}
