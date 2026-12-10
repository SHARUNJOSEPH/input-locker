using InputLocker.Core.Engine;
using InputLocker.Core.Hooks;

public class LockerEngineTests
{
    private sealed class FakeHooks : IHookSink
    {
        public bool IsSwallowing { get; set; }
    }
    private sealed class FakeCursor : ICursorGuard
    {
        public bool Confined { get; private set; }
        public int ReleaseCount { get; private set; }
        public void Confine() => Confined = true;
        public void Release() { Confined = false; ReleaseCount++; }
    }
    private sealed class FakeDevices : IDeviceControl
    {
        public List<string> Disabled { get; } = new();
        public List<string> Enabled { get; } = new();
        public IReadOnlyList<string> DisableTouchpads()
        {
            var ids = new List<string> { "HID\\001" };
            Disabled.AddRange(ids);
            return ids;
        }
        public void Enable(IReadOnlyList<string> ids) => Enabled.AddRange(ids);
    }

    private static (LockerEngine, FakeHooks, FakeCursor, FakeDevices) Make()
    {
        var h = new FakeHooks();
        var c = new FakeCursor();
        var d = new FakeDevices();
        return (new LockerEngine(h, c, d), h, c, d);
    }

    [Fact]
    public void Lock_Transitions_And_Activates()
    {
        var (e, h, c, d) = Make();
        e.Lock();
        Assert.Equal(LockerState.Locked, e.State);
        Assert.True(h.IsSwallowing);
        Assert.True(c.Confined);
        Assert.Single(d.Disabled);
    }

    [Fact]
    public void Lock_Is_Idempotent()
    {
        var (e, _, c, _) = Make();
        e.Lock();
        e.Lock();
        Assert.Equal(LockerState.Locked, e.State);
        Assert.True(c.Confined);
    }

    [Fact]
    public void Unlock_Restores()
    {
        var (e, h, c, d) = Make();
        e.Lock();
        e.Unlock();
        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.False(h.IsSwallowing);
        Assert.False(c.Confined);
        Assert.Single(d.Enabled);
    }

    [Fact]
    public void Unlock_When_Unlocked_Does_Nothing()
    {
        var (e, _, c, _) = Make();
        e.Unlock();
        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.Equal(0, c.ReleaseCount);
    }

    [Fact]
    public void ForceReset_From_Locked_Restores()
    {
        var (e, h, c, d) = Make();
        e.Lock();
        e.ForceReset();
        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.False(h.IsSwallowing);
        Assert.False(c.Confined);
        Assert.Single(d.Enabled);
    }

    [Fact]
    public void StateChanged_Fires_For_Each_Transition()
    {
        var (e, _, _, _) = Make();
        var seen = new List<LockerState>();
        e.StateChanged += (_, to) => seen.Add(to);
        e.Lock();
        e.Unlock();
        Assert.Equal(new[] { LockerState.Locking, LockerState.Locked, LockerState.Unlocking, LockerState.Unlocked }, seen);
    }
}