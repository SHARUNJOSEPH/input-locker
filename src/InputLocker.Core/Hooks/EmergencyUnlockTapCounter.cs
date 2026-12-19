using System;

namespace InputLocker.Core.Hooks;

/// <summary>
/// Pure timing helper for the keyboard emergency-unlock sequence: a run of rapid taps of the
/// same key (Esc) counts toward a threshold and resets when the gaps grow too long or another
/// key interrupts the run.
/// </summary>
/// <remarks>
/// Kept free of Win32 and thread affinity so the timing logic is unit-testable. Callers pass the
/// current monotonic time in milliseconds (<see cref="Environment.TickCount64"/> in production).
/// Taps arriving within <c>windowMs</c> of the previous tap extend the run; a longer gap starts a
/// new run. A non-positive <c>requiredTaps</c> disables the sequence.
/// </remarks>
public sealed class EmergencyUnlockTapCounter
{
    private int _count;
    private long _lastTapMs;
    private bool _hasLastTap;

    /// <summary>Current number of taps in the active run (exposed for diagnostics/tests).</summary>
    public int Count => _count;

    /// <summary>Forgets the active run.</summary>
    public void Reset()
    {
        _count = 0;
        _hasLastTap = false;
    }

    /// <summary>
    /// Records one tap at <paramref name="nowMs"/>. Returns true exactly once, on the tap that
    /// reaches <paramref name="requiredTaps"/> within the run; the run is then reset so subsequent
    /// taps start a fresh sequence.
    /// </summary>
    /// <param name="nowMs">Monotonic time in milliseconds.</param>
    /// <param name="windowMs">Maximum gap between consecutive taps; 0 or less means no time limit.</param>
    /// <param name="requiredTaps">Taps needed to fire; 0 or less disables the sequence.</param>
    public bool RegisterTap(long nowMs, int windowMs, int requiredTaps)
    {
        if (requiredTaps <= 0)
        {
            Reset();
            return false;
        }

        // A gap longer than the window starts a new run; so does a timestamp that went
        // backwards (a non-positive gap), which would otherwise extend a run indefinitely.
        if (_hasLastTap && windowMs > 0)
        {
            long gap = nowMs - _lastTapMs;
            if (gap <= 0 || gap > windowMs)
                Reset();
        }

        _count++;
        _lastTapMs = nowMs;
        _hasLastTap = true;

        if (_count >= requiredTaps)
        {
            Reset();
            return true;
        }

        return false;
    }
}
