namespace InputLocker.Core.Engine;

/// <summary>
/// Abstraction over touchpad device enable/disable so the state machine can be
/// unit-tested with a fake. The production implementation is <c>DeviceControl</c>.
/// </summary>
public interface IDeviceControl
{
    /// <summary>
    /// Disables every touchpad it can and returns the instance IDs it successfully
    /// disabled, so restore can re-enable exactly that set.
    /// </summary>
    IReadOnlyList<string> DisableTouchpads();

    /// <summary>Re-enables exactly the devices identified by <paramref name="instanceIds"/>.</summary>
    void Enable(IReadOnlyList<string> instanceIds);
}