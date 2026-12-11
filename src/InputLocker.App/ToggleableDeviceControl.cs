using System;
using System.Collections.Generic;
using InputLocker.Core.Engine;

namespace InputLocker.App;

/// <summary>
/// Wraps a real <see cref="IDeviceControl"/> behind a live <see cref="Enabled"/> flag so the
/// "block touchpads while locked" setting can change mid-session without rebuilding the
/// engine's device control.
/// </summary>
/// <remarks>
/// <para>
/// When enabled, calls delegate to the underlying control. When disabled, they act as a no-op
/// (returning an empty disabled set), so a lock that happens after the user turns the option
/// off leaves touchpads alone. Each lock reads the flag when <see cref="DisableTouchpads"/>
/// runs, so a change takes effect from the next lock — the engine never re-reads mid-lock.
/// </para>
/// <para>
/// Read and written from the UI thread only (the app's single-thread discipline: settings are
/// saved and locks are initiated on the dispatcher). The field is nonetheless marked volatile
/// so a hook-thread reader could never see a torn/stale value if that changes later.
/// </para>
/// </remarks>
internal sealed class ToggleableDeviceControl : IDeviceControl
{
    private readonly IDeviceControl _inner;

    private volatile bool _enabled;

    public ToggleableDeviceControl(IDeviceControl inner, bool enabled)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _enabled = enabled;
    }

    /// <summary>When false, all operations are no-ops (touchpads left enabled).</summary>
    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public IReadOnlyList<string> DisableTouchpads()
        => _enabled ? _inner.DisableTouchpads() : Array.Empty<string>();

    public void Enable(IReadOnlyList<string> instanceIds)
    {
        // Always delegate on enable: if the option was turned off after a lock that disabled
        // devices, the restore path must still re-enable the exact set captured at lock time.
        _inner.Enable(instanceIds);
    }
}
