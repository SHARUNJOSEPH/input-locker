using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using InputLocker.Native;
using InputLocker.Services;
using Xunit;

namespace InputLocker.Tests;

public class EndToEndTests
{
    [Fact]
    public void Test_HookManager_Install_And_Uninstall_ZeroElevation()
    {
        // Verifies that the low-level hooks install and uninstall cleanly as standard user
        using var hookManager = new HookManager();
        
        Assert.False(hookManager.IsSwallowing);

        // Installing hooks should never throw Win32Exception or access denied
        hookManager.InstallHooks();

        // Toggle swallowing state
        hookManager.IsSwallowing = true;
        Assert.True(hookManager.IsSwallowing);

        hookManager.IsSwallowing = false;
        Assert.False(hookManager.IsSwallowing);

        hookManager.UninstallHooks();
    }

    [Fact]
    public void Test_CursorConfinement_NativeApi()
    {
        // Tests that ClipCursor succeeds without elevation and can be released cleanly
        var rect = new NativeMethods.RECT(0, 0, 1, 1);
        bool clipResult = NativeMethods.ClipCursor(ref rect);
        Assert.True(clipResult, "ClipCursor should succeed in user session");

        // Release cursor
        bool releaseResult = NativeMethods.ClipCursor(IntPtr.Zero);
        Assert.True(releaseResult, "ClipCursor release should succeed");
    }

    [Fact]
    public void Test_Executable_Launches_And_Exits_Cleanly()
    {
        // Path to published executable
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string exePath = Path.Combine(repoRoot, "bin", "publish", "InputLocker.exe");

        if (!File.Exists(exePath))
        {
            // Fallback to debug build if publish folder not present
            exePath = Path.Combine(repoRoot, "dotnet", "InputLocker", "bin", "Debug", "net8.0-windows", "InputLocker.exe");
        }

        Assert.True(File.Exists(exePath), $"Executable should exist at {exePath}");

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);
        Assert.False(process.HasExited, "Process should start and remain running in tray");

        // Wait brief period for window message loop initialization
        Thread.Sleep(1000);

        // Verify process is running without error
        Assert.False(process.HasExited);

        // Clean termination
        process.Kill();
        process.WaitForExit(3000);
        Assert.True(process.HasExited);
    }
}
