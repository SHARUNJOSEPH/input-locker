using System;
using System.IO;
using System.Text.Json;

namespace InputLocker.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON at a caller-supplied path (by default
/// <c>%APPDATA%\InputLocker\settings.json</c>). Saves are atomic (temp file + replace) and a
/// missing or corrupt file falls back to fresh defaults.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _path;

    public SettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    /// <summary>The default settings path: <c>%APPDATA%\InputLocker\settings.json</c>.</summary>
    public static string DefaultPath()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "InputLocker",
            "settings.json");

    /// <summary>
    /// Read settings from disk. Any failure (missing file, invalid JSON, I/O error) yields a
    /// fresh <see cref="AppSettings"/> with defaults.
    /// </summary>
    public AppSettings Load()
    {
        try
        {
            // File.ReadAllText throws for a missing file, which the catch below turns into defaults.
            string json = File.ReadAllText(_path);
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                ?? new AppSettings();
            return Normalize(settings);
        }
        catch
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// Normalizes values a hand-edited or partial JSON file can leave null. An explicit
    /// <c>"PasswordHash": null</c> must not reach <see cref="PasswordHasher.Verify"/> (which
    /// throws on null) or leave <see cref="AppSettings.HasPassword"/> misread, so both password
    /// fields become empty strings — the same "no password set" state as a fresh file.
    /// </summary>
    private static AppSettings Normalize(AppSettings settings)
    {
        settings.PasswordHash ??= "";
        settings.PasswordSalt ??= "";
        return settings;
    }

    /// <summary>Write settings atomically: serialize to <c>path + ".tmp"</c>, then replace.</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string? directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        string tempPath = _path + ".tmp";
        File.WriteAllText(tempPath, json);

        if (File.Exists(_path))
            File.Replace(tempPath, _path, destinationBackupFileName: null);
        else
            File.Move(tempPath, _path);
    }
}
