namespace InputLocker.Core.Engine;

/// <summary>
/// Abstraction over OS cursor confinement (clip rectangle + visibility) so the state
/// machine can be unit-tested with a fake.
/// </summary>
public interface ICursorGuard
{
    /// <summary>Confines and hides the cursor. Safe to call when already confined.</summary>
    void Confine();

    /// <summary>
    /// Confines and shows the cursor inside the screen rectangle
    /// (<paramref name="left"/>, <paramref name="top"/>, <paramref name="right"/>,
    /// <paramref name="bottom"/>) and warps it to that rectangle's center, leaving the user
    /// able to click within it. Used to hand the password dialog a usable pointer without
    /// releasing the desktop. Safe to call repeatedly.
    /// </summary>
    void ConfineToRect(int left, int top, int right, int bottom);

    /// <summary>Releases confinement and restores cursor visibility. Safe when not confined.</summary>
    void Release();
}
