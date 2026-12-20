using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InputLocker.Core.Engine;
using InputLocker.Core.Hooks;
using InputLocker.Core.Settings;

// UseWindowsForms pulls in System.Windows.Forms via implicit usings, which makes TextBox and
// KeyEventArgs ambiguous; alias them to the WPF types this window uses.
using Brush = System.Windows.Media.Brush;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;

namespace InputLocker.App.UI;

/// <summary>
/// The settings dialog: hotkey capture, overlay opacity, behavior toggles and password
/// management. Changes are staged locally and only applied/persisted on Save.
/// </summary>
/// <remarks>
/// <para>
/// Hotkey fields are read-only text boxes that capture raw key presses rather than free text:
/// the string that ends up in settings is always the canonical form produced by
/// <see cref="HotkeyBinding.ToString"/> (e.g. <c>Ctrl+Alt+Shift+U</c>), never a hand-typed
/// variant the parser might reject.
/// </para>
/// <para>
/// Passwords are hashed the moment they are entered; only the resulting Base64 hash and salt
/// are held (and eventually written). The plaintext never leaves <see cref="PasswordBox"/>.
/// </para>
/// <para>
/// Save validates both hotkeys with <see cref="HotkeyBinding.TryParse"/> before writing
/// anything: an invalid combination keeps the dialog open with an inline error and no disk
/// or live-state change is made.
/// </para>
/// </remarks>
public partial class SettingsWindow : Window
{
    // A truly unmatchable binding: HotkeyBinding.Matches builds its combo set from Vk and the
    // modifier flags, so default (Vk 0, no modifiers) makes the trigger-key membership test
    // fail for every input. HookService also skips a default LockHotkey. Used to neutralise the
    // live hotkeys while a field is capturing, so re-capturing the current lock hotkey cannot
    // lock the app and close this window mid-capture.
    private static readonly HotkeyBinding InertBinding = default;

    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly HookService _hooks;
    private readonly Overlay.OverlayWindow? _overlay;
    private readonly Action<bool>? _setTouchpadsEnabled;

    private readonly HotkeyCapture _lockCapture;
    private readonly HotkeyCapture _unlockCapture;

    // Password staged in memory; assigned to the live settings only on Save.
    private string _stagedHash;
    private string _stagedSalt;

    // Wallpaper staged in memory; assigned to the live settings only on Save.
    private string _stagedWallpaper;

    // True while any hotkey field is capturing; the live bindings are neutralised then.
    private bool _captureActive;

    /// <param name="store">Persistence for the saved settings.</param>
    /// <param name="settings">The live settings instance the app already holds.</param>
    /// <param name="hooks">The running hook service whose bindings are updated on Save.</param>
    /// <param name="overlay">The overlay, so opacity and the unlock hint update immediately.</param>
    /// <param name="setTouchpadsEnabled">
    /// Sets the live "block touchpads while locked" flag on the app's device-control wrapper,
    /// so the toggle takes effect from the next lock without a restart.
    /// </param>
    public SettingsWindow(
        SettingsStore store,
        AppSettings settings,
        HookService hooks,
        Overlay.OverlayWindow? overlay,
        Action<bool>? setTouchpadsEnabled = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(hooks);

        _store = store;
        _settings = settings;
        _hooks = hooks;
        _overlay = overlay;
        _setTouchpadsEnabled = setTouchpadsEnabled;

        _stagedHash = settings.PasswordHash;
        _stagedSalt = settings.PasswordSalt;
        _stagedWallpaper = settings.Wallpaper;

        InitializeComponent();

        _lockCapture = new HotkeyCapture(LockHotkeyBox, settings.LockHotkey);
        _unlockCapture = new HotkeyCapture(UnlockHotkeyBox, settings.UnlockHotkey);

        OpacitySlider.Value = Math.Clamp(settings.Alpha, 0, 255);
        LockOnLaunchCheck.IsChecked = settings.LockOnLaunch;
        AudioFeedbackCheck.IsChecked = settings.AudioFeedback;
        TouchpadsCheck.IsChecked = settings.TouchpadsEnabled;
        AutostartCheck.IsChecked = settings.Autostart;

        UpdateOpacityLabel();
        UpdatePasswordStatus();
        UpdateWallpaperStatus();

        // If the window is closed while a field is capturing (Esc, tray, lock-driven close),
        // make sure the real hotkeys are put back — otherwise they would stay neutralised.
        Closed += (_, _) => RestoreLiveHotkeys();
    }

    // ---- Hotkey capture events --------------------------------------------

    private void OnHotkeyGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender == LockHotkeyBox)
        {
            BeginCapture(_lockCapture);
        }
        else if (sender == UnlockHotkeyBox)
        {
            BeginCapture(_unlockCapture);
        }
    }

    private void OnHotkeyLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender == LockHotkeyBox)
            _lockCapture.EndCapture();
        else if (sender == UnlockHotkeyBox)
            _unlockCapture.EndCapture();
        else
            return;

        // Moving focus straight to the other hotkey field keeps capture neutralised; only
        // restore the real bindings when focus has left both fields.
        bool stillInHotkeyField = ReferenceEquals(e.NewFocus, LockHotkeyBox)
            || ReferenceEquals(e.NewFocus, UnlockHotkeyBox);
        if (!stillInHotkeyField)
            RestoreLiveHotkeys();
    }

    /// <summary>
    /// Starts a capture after neutralising the live hotkeys. Only the first capture into a
    /// hotkey field enters this state; moving between the two fields keeps them neutralised
    /// (the focus-lost/again pair can otherwise restore prematurely).
    /// </summary>
    private void BeginCapture(HotkeyCapture capture)
    {
        if (!_captureActive)
        {
            _captureActive = true;
            _hooks.LockHotkey = InertBinding;
            _hooks.UnlockHotkey = InertBinding;
        }

        capture.BeginCapture();
    }

    /// <summary>
    /// Puts the last-SAVED hotkeys back on the hook service and clears the capture flag.
    /// Idempotent: safe to call when no capture was active, and safe when no combination was
    /// ever captured.
    /// </summary>
    /// <remarks>
    /// Restoration reads only the persisted <see cref="AppSettings"/> values — never the field
    /// text, which reflects the captured-but-unsaved combination. Otherwise Cancel / X / a
    /// lock-driven close would install a binding that was never saved (e.g. capture F10 then
    /// Cancel would lock with F10 for the rest of the session). Only the Save path assigns a
    /// newly captured binding to <see cref="_hooks"/>.
    /// </remarks>
    private void RestoreLiveHotkeys()
    {
        if (!_captureActive)
            return;

        _captureActive = false;

        _hooks.LockHotkey = HotkeyBinding.ParseOrDefault(_settings.LockHotkey, AppSettings.DefaultLockHotkey);
        _hooks.UnlockHotkey = HotkeyBinding.ParseOrDefault(_settings.UnlockHotkey, AppSettings.DefaultUnlockHotkey);
    }

    private void OnHotkeyPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender == LockHotkeyBox)
            _lockCapture.HandleKeyDown(e);
        else if (sender == UnlockHotkeyBox)
            _unlockCapture.HandleKeyDown(e);
    }

    private void OnHotkeyPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (sender == LockHotkeyBox)
            _lockCapture.HandleKeyUp(e);
        else if (sender == UnlockHotkeyBox)
            _unlockCapture.HandleKeyUp(e);
    }

    // ---- Opacity / password ------------------------------------------------

    private void OnOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // Fires during InitializeComponent (before the label field is assigned); guard.
        if (OpacityLabel is not null)
            UpdateOpacityLabel();
    }

    private void UpdateOpacityLabel()
    {
        int value = (int)Math.Round(OpacitySlider.Value);
        OpacityLabel.Text = $"{(int)Math.Round(value / 255.0 * 100)}%";
    }

    private void OnSetPasswordClick(object sender, RoutedEventArgs e)
    {
        string plaintext = NewPasswordBox.Password;
        if (string.IsNullOrEmpty(plaintext))
        {
            ShowError("Enter a password before choosing Set password.");
            return;
        }

        try
        {
            (string hash, string salt) = PasswordHasher.Hash(plaintext);
            _stagedHash = hash;
            _stagedSalt = salt;
        }
        catch (Exception ex)
        {
            ShowError($"Could not hash the password: {ex.Message}");
            return;
        }
        finally
        {
            // Drop the plaintext from the control as soon as it has been hashed.
            NewPasswordBox.Clear();
        }

        ClearError();
        UpdatePasswordStatus();
    }

    private void OnClearPasswordClick(object sender, RoutedEventArgs e)
    {
        _stagedHash = "";
        _stagedSalt = "";
        NewPasswordBox.Clear();
        ClearError();
        UpdatePasswordStatus();
    }

    private void UpdatePasswordStatus()
    {
        bool hasPassword = !string.IsNullOrEmpty(_stagedHash);
        PasswordStatusText.Text = hasPassword
            ? "A password is set. It will be required to unlock."
            : "No password set. Unlock requires only the unlock hotkey.";
        PasswordStatusText.Foreground = hasPassword
            ? (Brush)FindResource("SuccessText")
            : (Brush)FindResource("TextMuted");
    }

    // ---- About / credits ---------------------------------------------------

    private void OnAboutClick(object sender, RoutedEventArgs e)
    {
        // Single instance, owned by this window so it centres over Settings and closes with it.
        // It shares the settings store and live settings so its preferences toggles apply
        // immediately — they are owned by About, not by this window.
        var about = new AboutWindow(_store, _settings) { Owner = this };
        about.ShowDialog();
    }

    // ---- Wallpaper ---------------------------------------------------------

    private void OnChooseWallpaperClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a lock screen background",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true)
            return;

        string path = dialog.FileName;
        string? reason = WallpaperPolicy.DescribeRejection(path);
        if (reason != null)
        {
            ShowError(reason);
            return;
        }

        _stagedWallpaper = path;
        ClearError();
        UpdateWallpaperStatus();
    }

    private void OnClearWallpaperClick(object sender, RoutedEventArgs e)
    {
        _stagedWallpaper = "";
        ClearError();
        UpdateWallpaperStatus();
    }

    private void UpdateWallpaperStatus()
    {
        bool hasImage = !string.IsNullOrWhiteSpace(_stagedWallpaper);
        WallpaperStatusText.Text = hasImage
            ? _stagedWallpaper
            : "No image selected — showing the plain tint.";
        WallpaperStatusText.Foreground = hasImage
            ? (Brush)FindResource("TextPrimary")
            : (Brush)FindResource("TextMuted");
        WallpaperStatusText.ToolTip = hasImage ? _stagedWallpaper : null;
    }

    // ---- Save / Cancel -----------------------------------------------------

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!HotkeyBinding.TryParse(_lockCapture.Text, out HotkeyBinding lockBinding))
        {
            ShowError($"The lock hotkey \"{_lockCapture.Text}\" is not valid. Try again.");
            return;
        }

        if (!HotkeyBinding.TryParse(_unlockCapture.Text, out HotkeyBinding unlockBinding))
        {
            ShowError($"The unlock hotkey \"{_unlockCapture.Text}\" is not valid. Try again.");
            return;
        }

        // HotkeyBinding equality includes Raw; compare the semantic fields so a legacy
        // "ctrl+f11" and a canonical "Ctrl+F11" are recognised as the same binding.
        if (SameBinding(lockBinding, unlockBinding))
        {
            ShowError("The lock and unlock hotkeys must be different.");
            return;
        }

        // A password typed but never confirmed with "Set password" should still be honoured:
        // hash and stage it now, so Save does not silently discard it.
        if (NewPasswordBox.Password.Length > 0)
        {
            try
            {
                (string hash, string salt) = PasswordHasher.Hash(NewPasswordBox.Password);
                _stagedHash = hash;
                _stagedSalt = salt;
            }
            catch (Exception ex)
            {
                ShowError($"Could not hash the password: {ex.Message}");
                return;
            }
            finally
            {
                NewPasswordBox.Clear();
            }
        }

        int alpha = (int)Math.Round(OpacitySlider.Value);
        bool autostart = AutostartCheck.IsChecked == true;
        bool autostartChanged = autostart != _settings.Autostart;

        // Build the updated snapshot; nothing live is touched until it is safely written.
        var updated = new AppSettings
        {
            Alpha = alpha,
            LockOnLaunch = LockOnLaunchCheck.IsChecked == true,
            AudioFeedback = AudioFeedbackCheck.IsChecked == true,
            TouchpadsEnabled = TouchpadsCheck.IsChecked == true,
            Autostart = autostart,
            LockHotkey = lockBinding.ToString(),
            UnlockHotkey = unlockBinding.ToString(),
            PasswordHash = _stagedHash,
            PasswordSalt = _stagedSalt,
            Wallpaper = _stagedWallpaper,
            // Owned by the About window now; preserve the live values across a Settings save.
            TelemetryEnabled = _settings.TelemetryEnabled,
            AutoCheckUpdates = _settings.AutoCheckUpdates,
        };

        // The registry entry is a side effect outside the settings file. Apply it first; if the
        // file save then fails, revert it so HKCU and disk stay consistent and the dialog can
        // stay open without having half-applied anything.
        if (autostartChanged)
        {
            string? exePath = Environment.ProcessPath;
            if (autostart && string.IsNullOrWhiteSpace(exePath))
            {
                ShowError("Could not resolve this executable's path for autostart.");
                return;
            }

            try
            {
                AutostartService.Set(autostart, exePath ?? "");
            }
            catch (Exception ex)
            {
                ShowError($"Could not update the autostart entry: {ex.Message}");
                return;
            }
        }

        try
        {
            _store.Save(updated);
        }
        catch (Exception ex)
        {
            if (autostartChanged)
            {
                try
                {
                    AutostartService.Set(_settings.Autostart, Environment.ProcessPath ?? "");
                }
                catch (Exception)
                {
                    // Best-effort revert; the error below already tells the user the save failed.
                }
            }

            ShowError($"Could not save settings: {ex.Message}");
            return;
        }

        // Copy the saved values onto the live instance the app already holds.
        _settings.Alpha = updated.Alpha;
        _settings.LockOnLaunch = updated.LockOnLaunch;
        _settings.AudioFeedback = updated.AudioFeedback;
        _settings.TouchpadsEnabled = updated.TouchpadsEnabled;
        _settings.Autostart = updated.Autostart;
        _settings.LockHotkey = updated.LockHotkey;
        _settings.UnlockHotkey = updated.UnlockHotkey;
        _settings.PasswordHash = updated.PasswordHash;
        _settings.PasswordSalt = updated.PasswordSalt;
        _settings.Wallpaper = updated.Wallpaper;
        _settings.TelemetryEnabled = updated.TelemetryEnabled;
        _settings.AutoCheckUpdates = updated.AutoCheckUpdates;

        // Apply immediately: hook bindings, overlay opacity and unlock hint, and the live
        // touchpad-blocking flag (takes effect from the next lock; engine collaborators are
        // not rebuilt).
        _hooks.LockHotkey = lockBinding;
        _hooks.UnlockHotkey = unlockBinding;
        _setTouchpadsEnabled?.Invoke(updated.TouchpadsEnabled);

        if (_overlay is not null)
        {
            _overlay.OverlayOpacity = OverlayTint.OpacityFromAlpha(alpha);
            _overlay.SetUnlockHint(_settings.UnlockHotkey);
            _overlay.SetWallpaper(_settings.Wallpaper);
        }

        // Shown modeless (Show(), not ShowDialog()), so DialogResult is not settable here.
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>Esc closes the dialog from anywhere except while a hotkey field is capturing it.</summary>
    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled)
        {
            e.Handled = true;
            Close();
        }
    }

    /// <summary>Semantic equality of two bindings: same base key and same modifier set.</summary>
    private static bool SameBinding(HotkeyBinding a, HotkeyBinding b)
        => a.Vk == b.Vk && a.Ctrl == b.Ctrl && a.Alt == b.Alt && a.Shift == b.Shift && a.Win == b.Win;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void ClearError()
    {
        ErrorText.Text = "";
        ErrorText.Visibility = Visibility.Collapsed;
    }

    /// <summary>Clears any inline error when the user edits a field, so stale errors do not linger.</summary>
    private void OnFieldChanged(object? sender, RoutedEventArgs e)
    {
        // May fire during InitializeComponent (before ErrorText exists).
        if (ErrorText is not null)
            ClearError();
    }

    // ---- Hotkey capture ----------------------------------------------------

    /// <summary>
    /// Captures a key combination from a read-only <see cref="TextBox"/> and stores its
    /// canonical string form.
    /// </summary>
    /// <remarks>
    /// Pressing a modifier updates a live preview (<c>Ctrl+Alt+…</c>); pressing a non-modifier
    /// key finalises the combination (modifiers + base key). Releasing the last modifier when
    /// no base key was pressed finalises a modifiers-only combination (permitted only when at
    /// least two modifiers were held, which the parser also enforces). Escape cancels the
    /// in-progress capture and restores the previously stored binding; Tab is left to normal
    /// focus navigation.
    /// </remarks>
    private sealed class HotkeyCapture
    {
        private readonly TextBox _box;
        private string _stored;
        private bool _capturing;
        private bool _baseCaptured;

        // Modifiers we have seen go down and not yet come up during this capture. Tracked
        // explicitly rather than via Keyboard.Modifiers so capture is reliable regardless of
        // how WPF's global modifier state lags the local key events.
        private ModifierKeys _heldModifiers;

        // Largest modifier set seen during the current gesture; used to finalise a
        // modifiers-only binding when every modifier is released.
        private ModifierKeys _peakModifiers;

        public HotkeyCapture(TextBox box, string initial)
        {
            _box = box ?? throw new ArgumentNullException(nameof(box));
            _stored = initial ?? "";
            _box.Text = _stored;
        }

        /// <summary>The currently stored (canonical or original) hotkey string.</summary>
        public string Text => _stored;

        public void BeginCapture()
        {
            _capturing = true;
            _baseCaptured = false;
            _heldModifiers = ModifierKeys.None;
            _peakModifiers = ModifierKeys.None;
            _box.Text = "Press keys…";
        }

        public void EndCapture()
        {
            _capturing = false;
            _baseCaptured = false;
            _heldModifiers = ModifierKeys.None;
            _peakModifiers = ModifierKeys.None;

            // Nothing captured (focus lost without a key): show the committed value again.
            _box.Text = _stored;
        }

        public void HandleKeyDown(KeyEventArgs e)
        {
            if (!_capturing)
                return;

            Key key = NormalizeKey(e);

            // Escape cancels the in-progress capture without changing the stored binding.
            if (key == Key.Escape)
            {
                e.Handled = true;
                _baseCaptured = false;
                _heldModifiers = ModifierKeys.None;
                _peakModifiers = ModifierKeys.None;
                _box.Text = _stored;
                return;
            }

            // Leave Tab to WPF's focus navigation (common keys are captured by clicking).
            if (key == Key.Tab)
                return;

            e.Handled = true;

            if (TryGetModifier(key, out ModifierKeys pressedModifier))
            {
                _heldModifiers |= pressedModifier;
                if (CountModifiers(_heldModifiers) > CountModifiers(_peakModifiers))
                    _peakModifiers = _heldModifiers;

                // Live preview while modifiers are held.
                _box.Text = PreviewText(_heldModifiers);
                return;
            }

            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0)
                return;

            ModifierKeys mods = _heldModifiers;
            var binding = new HotkeyBinding(
                vk,
                (mods & ModifierKeys.Control) != 0,
                (mods & ModifierKeys.Alt) != 0,
                (mods & ModifierKeys.Shift) != 0,
                (mods & ModifierKeys.Windows) != 0,
                string.Empty);

            string canonical = binding.ToString();
            if (string.IsNullOrEmpty(canonical))
                return;

            _stored = canonical;
            _box.Text = canonical;
            _baseCaptured = true;
            _peakModifiers = ModifierKeys.None;
        }

        public void HandleKeyUp(KeyEventArgs e)
        {
            if (!_capturing)
                return;

            Key key = NormalizeKey(e);
            if (!TryGetModifier(key, out ModifierKeys releasedModifier))
                return;

            e.Handled = true;

            // Clear this modifier as soon as its key-up arrives.
            _heldModifiers &= ~releasedModifier;

            // A base key was already captured: releasing modifiers just ends the gesture.
            if (_baseCaptured)
                return;

            // Wait until every modifier is up without a base key having been pressed.
            if (CountModifiers(_heldModifiers) != 0)
                return;

            // Finalise a modifiers-only binding only when at least two were held (single-modifier
            // bindings are rejected by the parser too). Otherwise drop the live preview back to
            // the committed value.
            if (CountModifiers(_peakModifiers) < 2)
            {
                _box.Text = _stored;
                _peakModifiers = ModifierKeys.None;
                return;
            }

            var binding = new HotkeyBinding(
                0,
                (_peakModifiers & ModifierKeys.Control) != 0,
                (_peakModifiers & ModifierKeys.Alt) != 0,
                (_peakModifiers & ModifierKeys.Shift) != 0,
                (_peakModifiers & ModifierKeys.Windows) != 0,
                string.Empty);

            string canonical = binding.ToString();
            if (!string.IsNullOrEmpty(canonical))
            {
                _stored = canonical;
                _box.Text = canonical;
            }

            _peakModifiers = ModifierKeys.None;
        }

        private static Key NormalizeKey(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed)
                key = e.ImeProcessedKey;
            return key;
        }

        private static bool TryGetModifier(Key key, out ModifierKeys modifier)
        {
            switch (key)
            {
                case Key.LeftCtrl:
                case Key.RightCtrl:
                case Key.LeftAlt:
                case Key.RightAlt:
                case Key.LeftShift:
                case Key.RightShift:
                case Key.LWin:
                case Key.RWin:
                    modifier = ModifierFor(key);
                    return true;
                default:
                    modifier = ModifierKeys.None;
                    return false;
            }
        }

        private static ModifierKeys ModifierFor(Key key) => key switch
        {
            Key.LeftCtrl or Key.RightCtrl => ModifierKeys.Control,
            Key.LeftAlt or Key.RightAlt => ModifierKeys.Alt,
            Key.LeftShift or Key.RightShift => ModifierKeys.Shift,
            Key.LWin or Key.RWin => ModifierKeys.Windows,
            _ => ModifierKeys.None,
        };

        private static int CountModifiers(ModifierKeys mods)
        {
            int count = 0;
            if ((mods & ModifierKeys.Control) != 0) count++;
            if ((mods & ModifierKeys.Alt) != 0) count++;
            if ((mods & ModifierKeys.Shift) != 0) count++;
            if ((mods & ModifierKeys.Windows) != 0) count++;
            return count;
        }

        private static string PreviewText(ModifierKeys mods)
        {
            string text = "";
            if ((mods & ModifierKeys.Control) != 0) text += "Ctrl+";
            if ((mods & ModifierKeys.Alt) != 0) text += "Alt+";
            if ((mods & ModifierKeys.Shift) != 0) text += "Shift+";
            if ((mods & ModifierKeys.Windows) != 0) text += "Win+";
            return text + "…";
        }
    }
}
