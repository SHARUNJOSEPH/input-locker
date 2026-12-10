using System;
using Microsoft.Win32;

namespace InputLocker.Core.Settings;

/// <summary>
/// Registers or removes the current user's autostart entry under
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>, value name <c>InputLocker</c>.
/// </summary>
public static class AutostartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "InputLocker";

    /// <summary>
    /// Enable or disable autostart. When enabling, the Run value launches <paramref name="exePath"/>
    /// minimized at login; when disabling, the value is removed if present.
    /// </summary>
    public static void Set(bool enabled, string exePath)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Could not open HKCU\\{RunKeyPath}.");

        if (enabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
            key.SetValue(ValueName, $"\"{exePath}\" --minimized", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
