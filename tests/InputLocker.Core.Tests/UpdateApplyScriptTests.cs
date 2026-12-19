using InputLocker.Core.Update;

namespace InputLocker.Core.Tests;

public class UpdateApplyScriptTests
{
    [Fact]
    public void Build_WaitsForTheProcess_CopiesThenRelaunchesWithNoLock()
    {
        string script = UpdateApplyScript.Build(
            processId: 4242,
            newExe: @"C:\Temp\InputLocker-Update.exe",
            targetExe: @"C:\Program Files\Input Locker\InputLocker.exe",
            scriptPath: @"C:\Temp\apply-update.bat");

        Assert.Contains("\"PID eq 4242\"", script);
        Assert.Contains("goto wait", script);
        Assert.Contains(@"copy /Y ""C:\Temp\InputLocker-Update.exe"" ""C:\Program Files\Input Locker\InputLocker.exe""", script);
        Assert.Contains("--no-lock", script);
        Assert.Contains(@"start """, script);
        Assert.Contains(@"C:\Temp\apply-update.bat", script);
        Assert.DoesNotContain("\"copy /Y\"", script);
    }

    [Fact]
    public void Build_RejectsEmptyPaths()
    {
        Assert.Throws<ArgumentException>(() => UpdateApplyScript.Build(1, "", "t", "s"));
        Assert.Throws<ArgumentException>(() => UpdateApplyScript.Build(1, "n", "  ", "s"));
    }
}
