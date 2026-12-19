using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace InputLocker.App;

/// <summary>
/// Process-level identity helpers shared by the About window and telemetry.
/// </summary>
internal static class AppInfo
{
    /// <summary>
    /// The app's display version, e.g. "1.0.0", taken from the assembly's informational version
    /// (the csproj &lt;Version&gt;) and falling back to the assembly version.
    /// </summary>
    public static Version ResolveVersion()
    {
        string? informational = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            int plus = informational.IndexOf('+');
            string core = plus >= 0 ? informational[..plus] : informational;
            if (Version.TryParse(core, out Version? parsed))
                return parsed;
        }

        return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
    }

    /// <summary>The short version string used in analytics, e.g. "1.0.0".</summary>
    public static string VersionString()
    {
        Version v = ResolveVersion();
        return $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}" + (v.Revision > 0 ? $".{v.Revision}" : "");
    }

    /// <summary>
    /// True when running inside an MSIX / Microsoft Store package container. Uses the same
    /// signal as the legacy app: GetCurrentPackageFullName returns ERROR_SUCCESS or
    /// ERROR_INSUFFICIENT_BUFFER inside a package, APPMODEL_ERROR_NO_PACKAGE otherwise.
    /// </summary>
    public static bool IsMicrosoftStore()
    {
        try
        {
            uint length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            return result is 0 or 122;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);
}
