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
}
