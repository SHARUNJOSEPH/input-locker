using InputLocker.Core.Hooks;

namespace InputLocker.Core.Engine;

/// <summary>
/// Owns the four-state lock lifecycle and orchestrates the side effects of locking and
/// unlocking: input swallowing (via <see cref="IHookSink"/>), cursor confinement, and
/// touchpad device control.
/// </summary>
/// <remarks>
/// <para>
/// State transitions are the source of truth: the engine always reaches the terminal state
/// even when a collaborator fails. Every collaborator call is best-effort (exceptions are
/// swallowed) so, for example, a failed cursor clip cannot leave input swallowing stuck on.
/// </para>
/// <para>
/// Activation order (locking): confine cursor, disable touchpads, then enable swallowing.
/// Restoration order (unlocking): stop swallowing first, re-enable devices, then release the
/// cursor — so no input is dropped while the system is being restored.
/// </para>
/// </remarks>
public sealed class LockerEngine
{
    private readonly IHookSink _hooks;
    private readonly ICursorGuard _cursor;
    private readonly IDeviceControl _devices;

    private readonly object _gate = new();

    private LockerState _state = LockerState.Unlocked;

    // The exact device set that was disabled while locking, so restoration is precise.
    private IReadOnlyList<string> _disabledDevices = Array.Empty<string>();

    public LockerEngine(IHookSink hooks, ICursorGuard cursor, IDeviceControl devices)
    {
        _hooks = hooks ?? throw new ArgumentNullException(nameof(hooks));
        _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
    }

    /// <summary>Current FSM state.</summary>
    public LockerState State
    {
        get
        {
            lock (_gate)
                return _state;
        }
    }

    /// <summary>True while locked or in the process of unlocking (input still logically locked).</summary>
    public bool IsLocked
    {
        get
        {
            lock (_gate)
                return _state is LockerState.Locked or LockerState.Unlocking;
        }
    }

    /// <summary>
    /// Raised for every state transition as <c>(from, to)</c>. Handlers run on the thread
    /// that initiated the transition, after the state change has been committed.
    /// </summary>
    public event Action<LockerState, LockerState>? StateChanged;

    /// <summary>
    /// Locks input. Idempotent: a no-op unless the engine is currently
    /// <see cref="LockerState.Unlocked"/> (so calls while Locked, Locking or Unlocking do nothing).
    /// </summary>
    public void Lock()
    {
        LockerState from;
        lock (_gate)
        {
            // Only Unlocked may begin a lock. Locked/Locking are idempotent no-ops, and
            // Unlocking already counts as locked (IsLocked) — locking during restore would be
            // an out-of-spec Unlocking->Locking transition.
            if (_state != LockerState.Unlocked)
                return;

            from = _state;
            _state = LockerState.Locking;
        }
        RaiseStateChanged(from, LockerState.Locking);

        // Activation order (binding): confine the cursor, cut the touchpads, then begin
        // swallowing. Each step is best-effort; a failure must not abort the transition.
        Attempt(_cursor.Confine);

        IReadOnlyList<string> disabled = Array.Empty<string>();
        try
        {
            disabled = _devices.DisableTouchpads() ?? Array.Empty<string>();
        }
        catch (Exception)
        {
            // Best-effort: without a disabled set there is simply nothing to re-enable.
        }

        // Commit the swallow and the terminal transition atomically with the state check, so
        // a concurrent ForceReset cannot interleave between "still Locking" and "swallowing
        // on". If a reset intervened, we must undo the activation we already performed
        // (cursor confined, touchpads disabled) or swallowing/cursor/devices would be left on
        // while State reads Unlocked.
        bool committed;
        IReadOnlyList<string> toRestore;
        lock (_gate)
        {
            if (_state == LockerState.Locking)
            {
                _disabledDevices = disabled;
                Attempt(() => _hooks.IsSwallowing = true);
                from = _state;
                _state = LockerState.Locked;
                committed = true;
                toRestore = Array.Empty<string>();
            }
            else
            {
                committed = false;
                toRestore = disabled;
                _disabledDevices = Array.Empty<string>();
            }
        }

        if (!committed)
        {
            // A reset won the race. Re-run the restore trio for the work we did after it, so
            // the physical state matches the Unlocked state it reported.
            Attempt(() => _hooks.IsSwallowing = false);
            Attempt(() => _devices.Enable(toRestore));
            Attempt(_cursor.Release);
            return;
        }

        RaiseStateChanged(from, LockerState.Locked);
    }

    /// <summary>
    /// Unlocks input. Idempotent: a no-op unless currently <see cref="LockerState.Locked"/>.
    /// </summary>
    public void Unlock()
    {
        LockerState from;
        IReadOnlyList<string> toEnable;
        lock (_gate)
        {
            if (_state != LockerState.Locked)
                return;

            from = _state;
            _state = LockerState.Unlocking;
            toEnable = _disabledDevices;
            _disabledDevices = Array.Empty<string>();
        }
        RaiseStateChanged(from, LockerState.Unlocking);

        // Restoration order (binding): stop swallowing first, then re-enable devices, then
        // release the cursor, so nothing is dropped mid-restore.
        Attempt(() => _hooks.IsSwallowing = false);
        Attempt(() => _devices.Enable(toEnable));
        Attempt(_cursor.Release);

        lock (_gate)
        {
            if (_state != LockerState.Unlocking)
                return;

            from = _state;
            _state = LockerState.Unlocked;
        }
        RaiseStateChanged(from, LockerState.Unlocked);
    }

    /// <summary>
    /// Failure-safe recovery: returns to <see cref="LockerState.Unlocked"/> from any state,
    /// always attempting every restore call. Safe to call repeatedly (the restore operations
    /// tolerate being called when nothing is confined).
    /// </summary>
    public void ForceReset()
    {
        LockerState from;
        IReadOnlyList<string> toEnable;
        lock (_gate)
        {
            from = _state;
            _state = LockerState.Unlocked;
            toEnable = _disabledDevices;
            _disabledDevices = Array.Empty<string>();
        }

        // Attempt all restores regardless of the previous state (decision: always attempted).
        Attempt(() => _hooks.IsSwallowing = false);
        Attempt(() => _devices.Enable(toEnable));
        Attempt(_cursor.Release);

        if (from != LockerState.Unlocked)
            RaiseStateChanged(from, LockerState.Unlocked);
    }

    private void RaiseStateChanged(LockerState from, LockerState to)
    {
        var handler = StateChanged;
        if (handler is null)
            return;

        foreach (Action<LockerState, LockerState> subscriber in handler.GetInvocationList())
        {
            try
            {
                subscriber(from, to);
            }
            catch (Exception)
            {
                // A misbehaving subscriber must not break the transition or other subscribers.
            }
        }
    }

    private static void Attempt(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Best-effort collaborator call: the FSM is the source of truth for state, and
            // every restore is still attempted, so swallow and continue.
        }
    }
}