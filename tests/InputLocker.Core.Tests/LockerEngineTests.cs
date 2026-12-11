using InputLocker.Core.Engine;
using InputLocker.Core.Hooks;

public class LockerEngineTests
{
    private sealed class FakeHooks : IHookSink
    {
        public bool IsSwallowing { get; set; }
        public bool DialogsOnly { get; set; }
    }
    private sealed class FakeCursor : ICursorGuard
    {
        public bool Confined { get; private set; }
        public int ReleaseCount { get; private set; }
        public (int Left, int Top, int Right, int Bottom)? LastRect { get; private set; }
        public void Confine() => Confined = true;
        public void ConfineToRect(int left, int top, int right, int bottom)
            => LastRect = (left, top, right, bottom);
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

    private sealed class ThrowingCursor : ICursorGuard
    {
        public void Confine() => throw new InvalidOperationException("confine failed");
        public void ConfineToRect(int left, int top, int right, int bottom)
            => throw new InvalidOperationException("confine-to-rect failed");
        public void Release() => throw new InvalidOperationException("release failed");
    }

    [Fact]
    public void Lock_Continues_When_Collaborator_Throws()
    {
        var h = new FakeHooks();
        var c = new ThrowingCursor();
        var d = new FakeDevices();
        var e = new LockerEngine(h, c, d);

        e.Lock();

        Assert.Equal(LockerState.Locked, e.State);
        Assert.True(h.IsSwallowing);
        Assert.Single(d.Disabled);
    }

    [Fact]
    public void ForceReset_Twice_Is_Safe()
    {
        var (e, h, c, d) = Make();
        e.Lock();
        e.ForceReset();
        e.ForceReset();

        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.False(h.IsSwallowing);
        Assert.False(c.Confined);
        // The second reset has nothing saved to re-enable.
        Assert.Single(d.Enabled);
    }

    [Fact]
    public void ForceReset_From_Unlocked_Raises_No_StateChanged()
    {
        var (e, _, _, _) = Make();
        var seen = new List<LockerState>();
        e.StateChanged += (_, to) => seen.Add(to);

        e.ForceReset();

        Assert.Empty(seen);
        Assert.Equal(LockerState.Unlocked, e.State);
    }

    [Fact]
    public void Lock_While_Unlocking_Is_NoOp()
    {
        var (e, h, _, _) = Make();
        e.Lock();

        var seen = new List<LockerState>();
        e.StateChanged += (_, to) =>
        {
            seen.Add(to);
            if (to == LockerState.Unlocking)
                e.Lock(); // must be ignored: already logically locked
        };

        e.Unlock();

        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.False(h.IsSwallowing);
        Assert.Equal(new[] { LockerState.Unlocking, LockerState.Unlocked }, seen);
    }

    private sealed class ResettingDevices : IDeviceControl
    {
        public Action? OnDisable { get; set; }
        public List<string> Enabled { get; } = new();

        public IReadOnlyList<string> DisableTouchpads()
        {
            OnDisable?.Invoke(); // simulate a concurrent ForceReset mid-activation
            return new List<string> { "HID\\001" };
        }

        public void Enable(IReadOnlyList<string> ids) => Enabled.AddRange(ids);
    }

    [Fact]
    public void Lock_Racing_A_ForceReset_Leaves_Nothing_Engaged()
    {
        var h = new FakeHooks();
        var c = new FakeCursor();
        var d = new ResettingDevices();
        var e = new LockerEngine(h, c, d);

        // ForceReset fires while Lock is still in Locking (between Confine and commit).
        d.OnDisable = e.ForceReset;

        e.Lock();

        // The reset won: the engine must not report Locked, and the activation work that
        // happened after the reset (swallow/cursor/devices) must have been undone.
        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.False(h.IsSwallowing);
        Assert.False(c.Confined);
        Assert.Single(d.Enabled); // the post-reset activation was restored
    }
}