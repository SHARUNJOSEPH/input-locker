using InputLocker.Core.Interop;

namespace InputLocker.Core.Engine;

/// <summary>
/// Win32-backed cursor confinement: clips the cursor to a zero-area rect at (0, 0), drives
/// the display counter negative to hide it, and restores the saved position and visibility
/// on release.
/// </summary>
/// <remarks>
/// The display counter manipulated by <c>ShowCursor</c> is process-global, so calls are
/// serialized and an internal flag makes repeated <see cref="Confine"/> calls idempotent
/// (never double-hiding the cursor). Both operations tolerate being called out of order.
/// </remarks>
public sealed class CursorGuard : ICursorGuard
{
    private readonly object _gate = new();

    private bool _confined;
    private bool _haveSavedPosition;
    private NativeMethods.POINT _savedPosition;

    /// <summary>Confines the cursor to (0, 0) and hides it. No-op if already confined.</summary>
    public void Confine()
    {
        lock (_gate)
        {
            if (_confined)
                return;

            // 1. Remember where the cursor was so Release can put it back.
            if (NativeMethods.GetCursorPos(out var position))
            {
                _savedPosition = position;
                _haveSavedPosition = true;
            }

            // 2. Warp the cursor to the top-left corner.
            NativeMethods.SetCursorPos(0, 0);

            // 3. Pin the clipping boundary to a zero-area rect at (0, 0).
            var clip = new NativeMethods.RECT(0, 0, 0, 0);
            NativeMethods.ClipCursor(ref clip);

            // 4. Drive the display counter negative to hide the cursor. Loop until the
            //    counter is < 0; each ShowCursor(false) decrements it by one.
            while (NativeMethods.ShowCursor(false) >= 0)
            {
            }

            _confined = true;
        }
    }

    /// <summary>
    /// Releases the clip, restores cursor visibility, and returns the cursor to its saved
    /// position. Safe to call when not confined.
    /// </summary>
    public void Release()
    {
        lock (_gate)
        {
            // 1. Release the clip (NULL restores the desktop bounds).
            NativeMethods.ClipCursor(IntPtr.Zero);

            // 2. Restore visibility unconditionally: loop until the counter is >= 0.
            while (NativeMethods.ShowCursor(true) < 0)
            {
            }

            // 3. Return the cursor to where it was when confined.
            if (_haveSavedPosition)
            {
                NativeMethods.SetCursorPos(_savedPosition.x, _savedPosition.y);
                _haveSavedPosition = false;
            }

            _confined = false;
        }
    }
}