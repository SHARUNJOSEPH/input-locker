using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using InputLocker.Core.Interop;
using InputLocker.Core.Settings;
using Point = System.Windows.Point;

namespace InputLocker.App.UI;

/// <summary>
/// Modal password prompt gating unlock when a password is configured.
/// </summary>
/// <remarks>
/// A wrong password keeps the dialog open, shows an error line, and leaves the field for a
/// retry; it never closes with a false "unlocked". Enter submits and Esc cancels
/// (<see cref="Window.DialogResult"/> false), which the caller treats as "stay locked". The
/// submitted plaintext is held only long enough to derive the PBKDF2 comparison and is then
/// cleared from the control.
/// </remarks>
public partial class PasswordDialog : Window
{
    private readonly string _hash;
    private readonly string _salt;

    // Captured in OnLoaded; 0 when the window never got a handle.
    private IntPtr _hwnd;

    /// <param name="hash">Stored Base64 PBKDF2 hash.</param>
    /// <param name="salt">Stored Base64 salt.</param>
    public PasswordDialog(string hash, string salt)
    {
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(salt);

        _hash = hash;
        _salt = salt;

        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>
    /// Raised once the dialog is placed on screen, with its bounds in physical screen pixels.
    /// The caller confines the cursor to this rect so the prompt is clickable while the rest of
    /// the desktop stays unavailable.
    /// </summary>
    public event Action<Rect>? Placed;

    /// <summary>True when the dialog closed with a verified password.</summary>
    public bool Verified { get; private set; }

    /// <summary>
    /// True when this dialog owns the system foreground window. The caller uses it while the
    /// prompt is open: the dialogs-only pass-through only delivers input to our own foreground
    /// window, so if the OS refused us the foreground the prompt would otherwise be visible but
    /// untypable while every keystroke is swallowed.
    /// </summary>
    public bool IsForeground =>
        _hwnd != IntPtr.Zero && NativeMethods.GetForegroundWindow() == _hwnd;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Best-effort only: a failure here must never break the lock/unlock flow, so the whole
        // sequence is wrapped and any throw is swallowed.
        try
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ForceForeground(_hwnd);
        }
        catch (Exception)
        {
            // Leaving _hwnd at zero makes IsForeground false, which the caller treats as the
            // "could not take the foreground" fallback.
        }

        PasswordInput.Focus();

        // PointToScreen yields physical pixels — the units ClipCursor expects.
        Point topLeft = PointToScreen(new Point(0, 0));
        Point bottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));
        Placed?.Invoke(new Rect(topLeft, bottomRight));
    }

    /// <summary>
    /// Pulls the dialog to the foreground despite the Windows foreground-lock rules, using the
    /// documented <c>AttachThreadInput</c> handshake: attach our thread to the current foreground
    /// thread, take the foreground, then detach. The OS can still refuse; <see cref="IsForeground"/>
    /// reports the outcome.
    /// </summary>
    private static void ForceForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        IntPtr foreground = NativeMethods.GetForegroundWindow();
        uint foregroundTid = foreground != IntPtr.Zero
            ? NativeMethods.GetWindowThreadProcessId(foreground, out _)
            : 0;
        uint ourTid = NativeMethods.GetCurrentThreadId();

        bool attached = false;
        if (foregroundTid != 0 && foregroundTid != ourTid)
            attached = NativeMethods.AttachThreadInput(ourTid, foregroundTid, true);

        try
        {
            NativeMethods.SetForegroundWindow(hwnd);
            NativeMethods.SetActiveWindow(hwnd);
        }
        finally
        {
            if (attached)
                NativeMethods.AttachThreadInput(ourTid, foregroundTid, false);
        }
    }

    private void OnVerifyClick(object sender, RoutedEventArgs e) => Verify();

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnPasswordKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Esc is already wired to Cancel via IsCancel; Enter is handled here so a stray
        // Input method cannot bypass the verify path.
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Verify();
        }
    }

    private void Verify()
    {
        string candidate = PasswordInput.Password;
        if (string.IsNullOrEmpty(candidate))
        {
            ShowError("Password cannot be empty.");
            return;
        }

        bool ok;
        try
        {
            ok = PasswordHasher.Verify(candidate, _hash, _salt);
        }
        catch (Exception)
        {
            // Malformed stored hash/salt must fail closed, not crash the elevated process.
            ok = false;
        }
        finally
        {
            PasswordInput.Clear();
        }

        if (!ok)
        {
            ShowError("Incorrect password. Try again.");
            PasswordInput.Focus();
            return;
        }

        Verified = true;
        DialogResult = true; // closes the dialog
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
