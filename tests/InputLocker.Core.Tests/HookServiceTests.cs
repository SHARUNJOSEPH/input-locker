using System.Collections.Generic;
using InputLocker.Core.Hooks;

public class HookServiceTests
{
    [Fact]
    public void Install_StartsThread_And_Uninstall_Stops_It()
    {
        using var svc = new HookService();
        svc.Install();
        Assert.True(svc.IsInstalled);
        svc.Uninstall();
        Assert.False(svc.IsInstalled);
    }

    [Fact]
    public void Install_Is_Idempotent()
    {
        using var svc = new HookService();
        svc.Install();
        svc.Install(); // must not throw or install twice
        Assert.True(svc.IsInstalled);
    }

    [Fact]
    public void Lock_Time_Snapshot_Is_Independent_Copy()
    {
        var active = new HashSet<int> { 0x5B }; // Win held while locking
        var snapshot = HookService.SnapshotIds(active);

        active.Clear(); // later releases must not mutate the snapshot

        Assert.Contains(0x5B, snapshot);
        Assert.NotSame(active, snapshot);
    }

    [Fact]
    public void ReleaseHeldAtLock_Consumes_Each_Key_Once()
    {
        var snapshot = new HashSet<int> { 0x5B };

        // First release of the held Win key passes it through (returns true) and consumes it.
        Assert.True(HookService.ReleaseHeldAtLock(snapshot, 0x5B));
        // A repeat/other release is not a lock-time key, so it does not force a pass-through.
        Assert.False(HookService.ReleaseHeldAtLock(snapshot, 0x5B));
        Assert.Empty(snapshot);
    }

    [Theory]
    [InlineData("F11", 0x7A, true)]           // base key of F11
    [InlineData("F11", 0xA2, false)]          // modifier of F11 (none) — Ctrl is not base
    [InlineData("Ctrl+Alt+Shift+U", 0x55, true)]  // base key U
    [InlineData("Ctrl+Alt+Shift+U", 0xA2, false)] // modifier Ctrl has no hidden key-up
    [InlineData("Ctrl+Alt+Shift", 0xA2, false)]   // modifiers-only: nothing hidden
    public void IsLockHotkeyBaseKey_Only_Matches_The_Base_Key(
        string hotkey, int vk, bool expected)
    {
        var binding = HotkeyBinding.Parse(hotkey);
        Assert.Equal(expected, HookService.IsLockHotkeyBaseKey(vk, binding));
    }

    [Fact]
    public void IsLockHotkeyBaseKey_Default_Binding_Matches_Nothing()
    {
        Assert.False(HookService.IsLockHotkeyBaseKey(0, default));
        Assert.False(HookService.IsLockHotkeyBaseKey(0x7A, default));
    }

    [Theory]
    [InlineData(0x7A, 0x7A, true)]   // matching key-up must be swallowed
    [InlineData(0x7A, 0xA2, false)]  // a modifier key-up must pass through
    [InlineData(0, 0x7A, false)]     // nothing pending
    [InlineData(0, 0, false)]        // nothing pending, key 0
    public void IsPendingLockKeyUp_Only_Matches_The_Swallowed_Key(
        int pending, int vk, bool expected)
    {
        Assert.Equal(expected, HookService.IsPendingLockKeyUp(pending, vk));
    }

    [Fact]
    public void DialogsOnly_Defaults_False()
    {
        using var svc = new HookService();
        Assert.False(svc.DialogsOnly);
    }

    [Fact]
    public void DialogsOnly_Is_Settable_Via_Interface()
    {
        using var svc = new HookService();
        IHookSink sink = svc;
        sink.DialogsOnly = true;
        Assert.True(svc.DialogsOnly);
        sink.DialogsOnly = false;
        Assert.False(svc.DialogsOnly);
    }

    [Theory]
    // swallowing, dialogsOnly, ownForeground -> pass through?
    [InlineData(true, true, true, true)]     // prompt in front: pass
    [InlineData(true, true, false, false)]   // prompt not in front: swallow
    [InlineData(true, false, true, false)]   // dialogs-only off: ordinary swallow
    [InlineData(true, false, false, false)]
    [InlineData(false, true, true, false)]   // not swallowing: never through this path
    [InlineData(false, false, true, false)]
    public void ShouldPassToOwnForeground_Only_When_All_Conditions_Hold(
        bool swallowing, bool dialogsOnly, bool ownForeground, bool expected)
    {
        Assert.Equal(
            expected,
            HookService.ShouldPassToOwnForeground(swallowing, dialogsOnly, ownForeground));
    }

    [Theory]
    // Win alone is a switch trigger.
    [InlineData(0x5B, new int[0], true)]      // LWin
    [InlineData(0x5C, new int[0], true)]      // RWin
    // Modifiers on their own are not shortcuts (their key-ups must not latch).
    [InlineData(0xA2, new int[0], false)]     // LCtrl
    [InlineData(0xA4, new int[] { 0x09 }, false)] // Alt held, LAlt key itself
    // Alt+Tab, Ctrl+Tab, Alt+Esc, Ctrl+Esc, Alt+F4.
    [InlineData(0x09, new int[] { 0xA4 }, true)]  // Tab with Alt
    [InlineData(0x09, new int[] { 0xA2 }, true)]  // Tab with Ctrl
    [InlineData(0x09, new int[0], false)]         // plain Tab (dialog focus navigation)
    [InlineData(0x1B, new int[] { 0xA5 }, true)]  // Esc with Alt
    [InlineData(0x1B, new int[] { 0xA3 }, true)]  // Esc with Ctrl
    [InlineData(0x1B, new int[0], false)]         // plain Esc (cancel)
    [InlineData(0x73, new int[] { 0xA4 }, true)]  // F4 with Alt
    [InlineData(0x73, new int[0], false)]         // plain F4
    public void IsSystemShortcut_Detects_Desktop_Switching_Keys(int vk, int[] held, bool expected)
    {
        var active = new HashSet<int>(held);
        Assert.Equal(expected, HookService.IsSystemShortcut(vk, active));
    }
}
