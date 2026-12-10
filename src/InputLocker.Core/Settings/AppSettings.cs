using System.Text.Json.Serialization;

namespace InputLocker.Core.Settings;

/// <summary>
/// Persisted application settings. Defaults mirror the legacy app's initial configuration.
/// Only the password hash and salt are stored; plaintext passwords never touch disk.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Overlay alpha, 0-255. Default 120.</summary>
    public int Alpha { get; set; } = 120;

    /// <summary>Lock immediately when the app launches. Default true.</summary>
    public bool LockOnLaunch { get; set; } = true;

    /// <summary>Play an audio cue on lock/unlock. Default false.</summary>
    public bool AudioFeedback { get; set; }

    /// <summary>Whether touchpads are disabled while locked. Default true.</summary>
    public bool TouchpadsEnabled { get; set; } = true;

    /// <summary>Launch automatically at login. Default false.</summary>
    public bool Autostart { get; set; }

    /// <summary>Hotkey that locks the machine. Default "F11".</summary>
    public string LockHotkey { get; set; } = "F11";

    /// <summary>Hotkey that unlocks the machine. Default "Ctrl+Alt+Shift+U".</summary>
    public string UnlockHotkey { get; set; } = "Ctrl+Alt+Shift+U";

    /// <summary>Base64-encoded PBKDF2 hash. Empty when no password is set.</summary>
    public string PasswordHash { get; set; } = "";

    /// <summary>Base64-encoded salt for <see cref="PasswordHash"/>. Empty when no password is set.</summary>
    public string PasswordSalt { get; set; } = "";

    /// <summary>True when a password has been configured. Not persisted.</summary>
    [JsonIgnore]
    public bool HasPassword => !string.IsNullOrEmpty(PasswordHash);
}
