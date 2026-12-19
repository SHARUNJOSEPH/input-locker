using System.Text.Json.Serialization;

namespace InputLocker.Core.Settings;

/// <summary>
/// Persisted application settings. Defaults mirror the legacy app's initial configuration.
/// Only the password hash and salt are stored; plaintext passwords never touch disk.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Default lock hotkey string (also the fallback for a corrupt persisted value).</summary>
    public const string DefaultLockHotkey = "F11";

    /// <summary>Default unlock hotkey string (also the fallback for a corrupt persisted value).</summary>
    public const string DefaultUnlockHotkey = "Ctrl+Alt+Shift+U";

    /// <summary>
    /// Default overlay opacity, 0-255 — 230 is 90%, visible at a glance on first lock.
    /// </summary>
    public const int DefaultAlpha = 230;

    /// <summary>Overlay alpha, 0-255. Default 90% (230).</summary>
    public int Alpha { get; set; } = DefaultAlpha;

    /// <summary>Lock immediately when the app launches. Default true.</summary>
    public bool LockOnLaunch { get; set; } = true;

    /// <summary>Play an audio cue on lock/unlock. Default false.</summary>
    public bool AudioFeedback { get; set; }

    /// <summary>Whether touchpads are disabled while locked. Default true.</summary>
    public bool TouchpadsEnabled { get; set; } = true;

    /// <summary>Launch automatically at login. Default false.</summary>
    public bool Autostart { get; set; }

    /// <summary>Hotkey that locks the machine. Default <see cref="DefaultLockHotkey"/>.</summary>
    public string LockHotkey { get; set; } = DefaultLockHotkey;

    /// <summary>Hotkey that unlocks the machine. Default <see cref="DefaultUnlockHotkey"/>.</summary>
    public string UnlockHotkey { get; set; } = DefaultUnlockHotkey;

    /// <summary>Base64-encoded PBKDF2 hash. Empty when no password is set.</summary>
    public string PasswordHash { get; set; } = "";

    /// <summary>Base64-encoded salt for <see cref="PasswordHash"/>. Empty when no password is set.</summary>
    public string PasswordSalt { get; set; } = "";

    /// <summary>
    /// Absolute path to an image shown behind the lock badge, or empty for the plain tint.
    /// Carried over from the legacy app's wallpaper option.
    /// </summary>
    public string Wallpaper { get; set; } = "";

    /// <summary>
    /// Anonymous usage analytics (Aptabase). Opt-out: on by default, matching the legacy app.
    /// No personal identifiers, no keystrokes, never blocks or retries when offline.
    /// </summary>
    public bool TelemetryEnabled { get; set; } = true;

    /// <summary>True once the one-time anonymous install ping has been recorded.</summary>
    public bool InstallRecorded { get; set; }

    /// <summary>Check GitHub Releases for a newer version on launch (offline-safe).</summary>
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>True when a password has been configured. Not persisted.</summary>
    [JsonIgnore]
    public bool HasPassword => !string.IsNullOrEmpty(PasswordHash);
}
