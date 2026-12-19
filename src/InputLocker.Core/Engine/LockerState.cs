namespace InputLocker.Core.Engine;

/// <summary>Lifecycle states of the input locker.</summary>
public enum LockerState
{
    /// <summary>Input flows normally; no confinement, devices enabled.</summary>
    Unlocked,

    /// <summary>Lock sequence in progress; input swallowing is being engaged.</summary>
    Locking,

    /// <summary>Fully locked: input swallowed, cursor confined, touchpads disabled.</summary>
    Locked,

    /// <summary>Unlock sequence in progress; restore calls are running.</summary>
    Unlocking,
}