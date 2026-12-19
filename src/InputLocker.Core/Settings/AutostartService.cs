using System.Diagnostics;

namespace InputLocker.Core.Settings;

/// <summary>
/// Registers or removes the per-user logon task that starts Input Locker at sign-in.
/// </summary>
/// <remarks>
/// A <c>HKCU\...\Run</c> entry cannot start this app: the executable's manifest requests
/// administrator, and Windows will not silently elevate a Run-key launch at logon, so the shell
/// drops it. A scheduled task with <c>RunLevel=Highest</c> is the supported way to auto-start an
/// elevated program at logon. The task launches the exe directly — no interpreter, no script.
/// </remarks>
public static class AutostartService
{
    /// <summary>Task name inside the \InputLocker folder, matching the legacy install layout.</summary>
    public const string TaskName = "InputLockerAutoStart";

    private const string TaskFolder = "InputLocker";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "InputLocker";

    /// <summary>
    /// Enables or disables logon autostart. Enabling registers a highest-privileges logon task
    /// and removes any stale Run-key entry; disabling removes both.
    /// </summary>
    /// <returns>Null on success, otherwise a human-readable reason the change failed.</returns>
    public static string? Set(bool enabled, string exePath)
    {
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(exePath))
                return "Could not resolve this executable's path for autostart.";

            string? create = RegisterTask(exePath);
            if (create != null)
                return create;

            // The Run entry is what previously failed silently; drop it so there is one mechanism.
            RemoveRunEntry();
            return null;
        }

        RemoveRunEntry();
        string? delete = DeleteTask();
        return delete;
    }

    /// <summary>True when the logon task is registered.</summary>
    public static bool IsRegistered()
    {
        CommandResult result = Run("schtasks", $"/Query /TN \"\\{TaskFolder}\\{TaskName}\"");
        return result.ExitCode == 0;
    }

    // ---- scheduled task ---------------------------------------------------

    private static string? RegisterTask(string exePath)
    {
        // /Create with /F overwrites an existing task, so enable is idempotent.
        string args =
            $"/Create /F /TN \"\\{TaskFolder}\\{TaskName}\" " +
            $"/TR \"\\\"{exePath}\\\" --minimized\" " +
            "/SC ONLOGON /RL HIGHEST /DELAY 0000:10";

        CommandResult result = Run("schtasks", args);
        if (result.ExitCode == 0)
            return null;

        return DescribeFailure(result, "Could not register the logon task");
    }

    private static string? DeleteTask()
    {
        if (!IsRegistered())
            return null;

        CommandResult result = Run("schtasks", $"/Delete /F /TN \"\\{TaskFolder}\\{TaskName}\"");
        return result.ExitCode == 0 ? null : DescribeFailure(result, "Could not remove the logon task");
    }

    // ---- legacy Run entry --------------------------------------------------

    private static void RemoveRunEntry()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key =
                Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
        catch (Exception)
        {
            // Best effort: a leftover Run value is inert (Windows refuses to elevate it anyway).
        }
    }

    // ---- process helper ----------------------------------------------------

    private readonly record struct CommandResult(int ExitCode, string Output);

    private static CommandResult Run(string fileName, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo(fileName, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using Process? process = Process.Start(startInfo);
            if (process is null)
                return new CommandResult(-1, "Could not start schtasks.");

            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(15_000);
            return new CommandResult(process.HasExited ? process.ExitCode : -1, output.Trim());
        }
        catch (Exception ex)
        {
            return new CommandResult(-1, ex.Message);
        }
    }

    private static string DescribeFailure(CommandResult result, string summary)
    {
        string detail = string.IsNullOrWhiteSpace(result.Output) ? "no output" : result.Output;
        return $"{summary}: {detail}";
    }
}
