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

    /// <summary>Hotkey that locks the machine. Default <see cref="DefaultLockHotkey"/>.</summary>
    public string LockHotkey { get; set; } = DefaultLockHotkey;

    /// <summary>Hotkey that unlocks the machine. Default <see cref="DefaultUnlockHotkey"/>.</summary>
    public string UnlockHotkey { get; set; } = DefaultUnlockHotkey;

    /// <summary>Base64-encoded PBKDF2 hash. Empty when no password is set.</summary>
    public string PasswordHash { get; set; } = "";

    /// <summary>Base64-encoded salt for <see cref="PasswordHash"/>. Empty when no password is set.</summary>
    public string PasswordSalt { get; set; } = "";

    /// <summary>True when a password has been configured. Not persisted.</summary>
    [JsonIgnore]
    public bool HasPassword => !string.IsNullOrEmpty(PasswordHash);
}
