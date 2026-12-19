using System.Text;

namespace InputLocker.Core.Update;

/// <summary>
/// Builds the one-shot bat file that replaces a running <c>InputLocker.exe</c>.
/// </summary>
/// <remarks>
/// Windows locks a running executable, so the app cannot overwrite itself. The app exits, the
/// bat waits for the process to disappear, copies the downloaded file over the installed exe,
/// then relaunches it. The relaunch passes <c>--no-lock</c> so the user is not immediately
/// locked out of the app they just updated.
/// </remarks>
public static class UpdateApplyScript
{
    /// <summary>
    /// Renders a batch script that waits for <paramref name="processId"/> to exit, copies
    /// <paramref name="newExe"/> over <paramref name="targetExe"/>, removes the download and
    /// itself, and relaunches the target with <c>--no-lock</c>.
    /// </summary>
    public static string Build(int processId, string newExe, string targetExe, string scriptPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newExe);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetExe);
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptPath);

        static string Quote(string s) => $"\"{s.TrimEnd('\\')}\"";

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("setlocal");
        sb.AppendLine("rem One-shot Input Locker self-update. Waits for the running app to exit,");
        sb.AppendLine("rem copies the downloaded exe over the installed one, then relaunches it.");
        sb.AppendLine($":wait");
        sb.AppendLine($"tasklist /FI \"PID eq {processId}\" 2>nul | find \"{processId}\" >nul");
        sb.AppendLine("if not errorlevel 1 (");
        sb.AppendLine("  ping -n 2 127.0.0.1 >nul");
        sb.AppendLine("  goto wait");
        sb.AppendLine(")");
        sb.AppendLine("ping -n 2 127.0.0.1 >nul");
        sb.AppendLine($"copy /Y {Quote(newExe)} {Quote(targetExe)} >nul");
        sb.AppendLine("if errorlevel 1 (");
        sb.AppendLine("  echo Update copy failed.");
        sb.AppendLine("  exit /b 1");
        sb.AppendLine(")");
        sb.AppendLine($"del /q {Quote(newExe)} >nul 2>nul");
        sb.AppendLine($"start \"\" {Quote(targetExe)} --no-lock");
        sb.AppendLine($"del /q {Quote(scriptPath)} >nul 2>nul");
        sb.AppendLine("exit /b 0");
        return sb.ToString();
    }
}
