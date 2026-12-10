namespace InputLocker.Core.Engine;

/// <summary>
/// Abstraction over OS cursor confinement (clip rectangle + visibility) so the state
/// machine can be unit-tested with a fake.
/// </summary>
public interface ICursorGuard
{
    /// <summary>Confines and hides the cursor. Safe to call when already confined.</summary>
    void Confine();

    /// <summary>Releases confinement and restores cursor visibility. Safe when not confined.</summary>
    void Release();
}