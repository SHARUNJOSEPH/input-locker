using System;
using System.Collections.Generic;

namespace InputLocker.Core.Hooks;

/// <summary>
/// A parsed hotkey: a base virtual key (or 0 for modifiers-only bindings) plus a set of
/// required modifiers. Ported from the legacy Python <c>hooks/hotkey.py</c>.
/// </summary>
public readonly record struct HotkeyBinding(int Vk, bool Ctrl, bool Alt, bool Shift, bool Win, string Raw)
{
    // Virtual-key codes.
    public const int VK_CONTROL = 0x11;
    public const int VK_LCONTROL = 0xA2;
    public const int VK_RCONTROL = 0xA3;
    public const int VK_SHIFT = 0x10;
    public const int VK_LSHIFT = 0xA0;
    public const int VK_RSHIFT = 0xA1;
    public const int VK_MENU = 0x12;
    public const int VK_LMENU = 0xA4;
    public const int VK_RMENU = 0xA5;
    public const int VK_LWIN = 0x5B;
    public const int VK_RWIN = 0x5C;

    // Keyboard message codes.
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;

    private static readonly HashSet<int> CtrlKeys = new() { VK_CONTROL, VK_LCONTROL, VK_RCONTROL };
    private static readonly HashSet<int> AltKeys = new() { VK_MENU, VK_LMENU, VK_RMENU };
    private static readonly HashSet<int> ShiftKeys = new() { VK_SHIFT, VK_LSHIFT, VK_RSHIFT };
    private static readonly HashSet<int> WinKeys = new() { VK_LWIN, VK_RWIN };

    // Named keys, insertion-ordered to mirror the Python table's reverse-lookup preference.
    private static readonly (string Name, int Code)[] NamedKeyList = BuildNamedKeys();
    private static readonly Dictionary<string, int> NamedKeys = BuildLookup();

    /// <summary>True when this binding has no base key (modifiers-only).</summary>
    public bool ModifiersOnly => Vk == 0;

    private static (string, int)[] BuildNamedKeys()
    {
        var list = new List<(string, int)>
        {
            ("BACKSPACE", 0x08),
            ("TAB", 0x09),
            ("CLEAR", 0x0C),
            ("ENTER", 0x0D),
            ("RETURN", 0x0D),
            ("PAUSE", 0x13),
            ("CAPSLOCK", 0x14),
            ("ESCAPE", 0x1B),
            ("ESC", 0x1B),
            ("SPACE", 0x20),
            ("PAGEUP", 0x21),
            ("PGUP", 0x21),
            ("PAGEDOWN", 0x22),
            ("PGDN", 0x22),
            ("END", 0x23),
            ("HOME", 0x24),
            ("LEFT", 0x25),
            ("UP", 0x26),
            ("RIGHT", 0x27),
            ("DOWN", 0x28),
            ("PRINTSCREEN", 0x2C),
            ("INSERT", 0x2D),
            ("INS", 0x2D),
            ("DELETE", 0x2E),
            ("DEL", 0x2E),
            ("SCROLLLOCK", 0x91),
        };
        for (int i = 1; i <= 24; i++)
            list.Add(($"F{i}", 0x6F + i));
        for (int i = 0; i <= 9; i++)
            list.Add((i.ToString(), 0x30 + i));
        for (char c = 'A'; c <= 'Z'; c++)
            list.Add((c.ToString(), c));
        return list.ToArray();
    }

    private static Dictionary<string, int> BuildLookup()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, code) in NamedKeyList)
            map[name] = code;
        return map;
    }

    /// <summary>Parse a hotkey string, throwing <see cref="FormatException"/> on invalid input.</summary>
    public static HotkeyBinding Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("Hotkey string cannot be empty");

        var tokens = new List<string>();
        foreach (var part in text.Split('+'))
        {
            foreach (var piece in part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var tok = piece.Trim().ToUpperInvariant();
                if (tok.Length > 0)
                    tokens.Add(tok);
            }
        }

        if (tokens.Count == 0)
            throw new FormatException($"No keys found in '{text}'");

        bool ctrl = false, alt = false, shift = false, win = false;
        string? baseKeyToken = null;

        foreach (var t in tokens)
        {
            if (t is "CTRL" or "CONTROL")
                ctrl = true;
            else if (t is "ALT" or "MENU")
                alt = true;
            else if (t == "SHIFT")
                shift = true;
            else if (t is "WIN" or "WINDOWS" or "SUPER")
                win = true;
            else
            {
                if (baseKeyToken is not null)
                    throw new FormatException(
                        $"Multiple base keys specified in '{text}' ('{baseKeyToken}' and '{t}')");
                baseKeyToken = t;
            }
        }

        int vk;
        if (baseKeyToken is null)
        {
            // Modifiers-only: require at least two modifiers to avoid accidental single-key unlocks.
            int modifierCount = (ctrl ? 1 : 0) + (alt ? 1 : 0) + (shift ? 1 : 0) + (win ? 1 : 0);
            if (modifierCount < 2)
                throw new FormatException(
                    $"Modifiers-only hotkey '{text}' needs at least two modifiers (e.g. Ctrl+Alt+Shift)");
            vk = 0;
        }
        else if (!NamedKeys.TryGetValue(baseKeyToken, out vk))
        {
            if (baseKeyToken.StartsWith("0X", StringComparison.Ordinal)
                && int.TryParse(baseKeyToken.AsSpan(2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var hexVk))
            {
                vk = hexVk;
            }
            else
            {
                throw new FormatException($"Unknown key '{baseKeyToken}' in '{text}'");
            }
        }

        return new HotkeyBinding(vk, ctrl, alt, shift, win, text.Trim());
    }

    /// <summary>Try to parse a hotkey string without throwing.</summary>
    public static bool TryParse(string text, out HotkeyBinding binding)
    {
        try
        {
            binding = Parse(text);
            return true;
        }
        catch (FormatException)
        {
            binding = default;
            return false;
        }
    }

    /// <summary>
    /// Parses <paramref name="text"/>, falling back to <paramref name="fallback"/> when it is
    /// empty/whitespace or invalid. A corrupt persisted value therefore still yields a live,
    /// working binding instead of the unmatchable <c>default</c>. Only an unparsable fallback
    /// returns <c>default</c>.
    /// </summary>
    public static HotkeyBinding ParseOrDefault(string? text, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(text) && TryParse(text, out HotkeyBinding parsed))
            return parsed;

        return TryParse(fallback, out HotkeyBinding fallbackBinding)
            ? fallbackBinding
            : default;
    }

    /// <summary>
    /// Check whether an incoming trigger key and the currently held keys satisfy this binding.
    /// Order-independent: triggers when <paramref name="triggerVk"/> is the base key or any of the
    /// required modifiers, provided all required keys are held and no extra modifiers are.
    /// </summary>
    public bool Matches(int triggerVk, IReadOnlySet<int> activeKeys)
    {
        ArgumentNullException.ThrowIfNull(activeKeys);

        var comboKeys = new HashSet<int>();
        if (Vk != 0)
            comboKeys.Add(Vk);
        if (Ctrl)
            comboKeys.UnionWith(CtrlKeys);
        if (Alt)
            comboKeys.UnionWith(AltKeys);
        if (Shift)
            comboKeys.UnionWith(ShiftKeys);
        if (Win)
            comboKeys.UnionWith(WinKeys);

        // The current event's key must belong to this combination.
        if (!comboKeys.Contains(triggerVk))
            return false;

        // Base key must be pressed (skip for modifiers-only bindings).
        if (Vk != 0 && triggerVk != Vk && !activeKeys.Contains(Vk))
            return false;

        bool hasCtrl = Intersects(activeKeys, CtrlKeys);
        bool hasAlt = Intersects(activeKeys, AltKeys);
        bool hasShift = Intersects(activeKeys, ShiftKeys);
        bool hasWin = Intersects(activeKeys, WinKeys);

        return hasCtrl == Ctrl
            && hasAlt == Alt
            && hasShift == Shift
            && hasWin == Win;
    }

    private static bool Intersects(IReadOnlySet<int> active, HashSet<int> set)
    {
        foreach (var key in set)
        {
            if (active.Contains(key))
                return true;
        }
        return false;
    }

    /// <summary>Canonical form, e.g. <c>"Ctrl+Alt+Shift+U"</c>.</summary>
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");

        if (Vk != 0)
            parts.Add(CanonicalName(Vk) ?? $"0x{Vk:02X}");

        return string.Join("+", parts);
    }

    private static string? CanonicalName(int vk)
    {
        // Prefer function-key / single-character names, matching the Python reference.
        foreach (var (name, code) in NamedKeyList)
        {
            if (code == vk && (name.StartsWith('F') || name.Length == 1))
                return name;
        }
        foreach (var (name, code) in NamedKeyList)
        {
            if (code == vk)
                return name;
        }
        return null;
    }
}
