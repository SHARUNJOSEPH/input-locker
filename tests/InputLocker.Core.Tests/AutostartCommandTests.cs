using InputLocker.Core.Settings;

namespace InputLocker.Core.Tests;

public class AutostartCommandTests
{
    [Fact]
    public void TaskName_IsUnderTheInputLockerFolder()
    {
        Assert.Equal("InputLockerAutoStart", AutostartService.TaskName);
    }

    [Fact]
    public void SetDisabled_DoesNotRequireAnExePath()
    {
        // Disabling must never fail because the path could not be resolved.
        string? result = AutostartService.Set(enabled: false, exePath: "");
        Assert.True(result is null || result.Contains("task", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SetEnabled_WithNoPath_ReportsAReasonInsteadOfThrowing()
    {
        string? result = AutostartService.Set(enabled: true, exePath: "   ");
        Assert.NotNull(result);
        Assert.Contains("path", result, StringComparison.OrdinalIgnoreCase);
    }
}
