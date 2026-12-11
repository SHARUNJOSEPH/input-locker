using System;
using System.Windows;
using System.Windows.Input;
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

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PasswordInput.Focus();

        // PointToScreen yields physical pixels — the units ClipCursor expects.
        Point topLeft = PointToScreen(new Point(0, 0));
        Point bottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));
        Placed?.Invoke(new Rect(topLeft, bottomRight));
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
