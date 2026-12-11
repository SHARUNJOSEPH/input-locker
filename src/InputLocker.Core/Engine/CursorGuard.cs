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
    // ShowCursor's counter is process-global and can be driven arbitrarily deep by other code in
    // the process; the loops that normalize it must terminate. This cap is far beyond any real
    // hide/show depth, so hitting it only means the counter was already pathological.
    private const int MaxShowCursorIterations = 256;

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

            // 1. Remember where the cursor was so Release can put it back. Only on the first
            //    confinement of a lock: a mid-lock ConfineToRect/Confine round-trip (password
            //    prompt) must not overwrite the position saved before locking.
            if (!_haveSavedPosition && NativeMethods.GetCursorPos(out var position))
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
            //    counter is < 0; each ShowCursor(false) decrements it by one. Bounded so a
            //    pathological counter can never hang the UI thread.
            for (int i = 0; i < MaxShowCursorIterations; i++)
            {
                if (NativeMethods.ShowCursor(false) < 0)
                    break;
            }

            _confined = true;
        }
    }

    /// <summary>
    /// Clips the cursor to <paramref name="rect"/> and shows it, warping to the rect center.
    /// Unlike <see cref="Confine"/> the pointer stays visible and clickable within the rect.
    /// </summary>
    public void ConfineToRect(int left, int top, int right, int bottom)
    {
        // Normalize a possibly inverted rect so ClipCursor is never handed a negative area.
        if (right < left)
            (left, right) = (right, left);
        if (bottom < top)
            (top, bottom) = (bottom, top);

        lock (_gate)
        {
            // Remember the pre-confinement position once, so Release restores it.
            if (!_haveSavedPosition && NativeMethods.GetCursorPos(out var position))
            {
                _savedPosition = position;
                _haveSavedPosition = true;
            }

            var clip = new NativeMethods.RECT(left, top, right, bottom);
            NativeMethods.ClipCursor(ref clip);

            // Show the pointer (counter >= 0) so it is visible inside the prompt. Bounded.
            for (int i = 0; i < MaxShowCursorIterations; i++)
            {
                if (NativeMethods.ShowCursor(true) >= 0)
                    break;
            }

            NativeMethods.SetCursorPos((left + right) / 2, (top + bottom) / 2);

            // This is the "visible, rect-clipped" mode, not the locked "hidden" mode. Leave
            // _confined false so a later Confine() (cancel path) re-hides and re-clips rather
            // than short-circuiting because the flag still read true.
            _confined = false;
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

            // 2. Restore visibility unconditionally: loop until the counter is >= 0. Bounded.
            for (int i = 0; i < MaxShowCursorIterations; i++)
            {
                if (NativeMethods.ShowCursor(true) >= 0)
                    break;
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