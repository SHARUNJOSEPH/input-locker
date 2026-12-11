using InputLocker.Core.Hooks;

public class EmergencyUnlockTapCounterTests
{
    [Fact]
    public void Fires_Exactly_On_The_Nth_Tap()
    {
        var counter = new EmergencyUnlockTapCounter();

        // 4 taps 200 ms apart, all inside a 1500 ms window.
        Assert.False(counter.RegisterTap(0, 1500, 4));
        Assert.False(counter.RegisterTap(200, 1500, 4));
        Assert.False(counter.RegisterTap(400, 1500, 4));
        Assert.True(counter.RegisterTap(600, 1500, 4));

        // Firing resets the run, so a stray fifth tap starts a new count.
        Assert.Equal(0, counter.Count);
        Assert.False(counter.RegisterTap(800, 1500, 4));
        Assert.Equal(1, counter.Count);
    }

    [Fact]
    public void Gap_Longer_Than_Window_Restarts_The_Run()
    {
        var counter = new EmergencyUnlockTapCounter();

        Assert.False(counter.RegisterTap(0, 1500, 4));
        Assert.False(counter.RegisterTap(100, 1500, 4));
        Assert.False(counter.RegisterTap(200, 1500, 4));

        // 2000 ms later — outside the 1500 ms window — so this is tap 1 of a fresh run.
        Assert.False(counter.RegisterTap(2200, 1500, 4));
        Assert.Equal(1, counter.Count);
    }

    [Fact]
    public void Gap_Exactly_At_Window_Still_Counts()
    {
        var counter = new EmergencyUnlockTapCounter();

        Assert.False(counter.RegisterTap(0, 1500, 4));
        // Exactly 1500 ms is within the window (only a *longer* gap restarts).
        Assert.False(counter.RegisterTap(1500, 1500, 4));
        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public void Explicit_Reset_Clears_The_Run()
    {
        var counter = new EmergencyUnlockTapCounter();

        counter.RegisterTap(0, 1500, 4);
        counter.RegisterTap(100, 1500, 4);
        counter.Reset();

        Assert.Equal(0, counter.Count);
        // After a reset, the next tap must restart from one, not resume at three.
        Assert.False(counter.RegisterTap(200, 1500, 4));
        Assert.Equal(1, counter.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositive_RequiredTaps_Disables_The_Sequence(int required)
    {
        var counter = new EmergencyUnlockTapCounter();

        for (long t = 0; t < 10; t++)
            Assert.False(counter.RegisterTap(t * 100, 1500, required));

        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public void NonPositive_Window_Means_No_Time_Limit()
    {
        var counter = new EmergencyUnlockTapCounter();

        Assert.False(counter.RegisterTap(0, 0, 4));
        Assert.False(counter.RegisterTap(100_000, 0, 4));
        Assert.False(counter.RegisterTap(200_000, 0, 4));
        Assert.True(counter.RegisterTap(300_000, 0, 4));
    }

    [Fact]
    public void Clock_Going_Backwards_Starts_A_New_Run()
    {
        var counter = new EmergencyUnlockTapCounter();

        Assert.False(counter.RegisterTap(1000, 1500, 4));
        // A negative gap means a newer tap with an earlier timestamp: treat as a new run.
        Assert.False(counter.RegisterTap(0, 1500, 4));
        Assert.Equal(1, counter.Count);
    }
}
