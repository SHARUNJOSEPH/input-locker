using System.Text.RegularExpressions;

namespace InputLocker.Core.Update;

/// <summary>
/// Strict numeric version comparison for release tags ("v0.3.0"), matching the legacy
/// updater: leading non-digits ignored, numeric segments compared, missing segments padded
/// with zeros. Strictly greater only — a downgrade is never offered.
/// </summary>
public static class SemanticVersion
{
    /// <summary>Parses a version string into its numeric segments (e.g. "v0.3.0" → 0,3,0).</summary>
    public static int[] Parse(string? version)
    {
        string clean = Regex.Replace((version ?? string.Empty).Trim(), @"^[^\d]*", string.Empty);
        if (clean.Length == 0)
            return new[] { 0 };

        var parts = new List<int>();
        foreach (string token in Regex.Split(clean, @"[.\-+]"))
        {
            if (int.TryParse(token, out int n))
                parts.Add(n);
            else
                break;
        }

        return parts.Count == 0 ? new[] { 0 } : parts.ToArray();
    }

    /// <summary>True when <paramref name="remote"/> is strictly newer than <paramref name="local"/>.</summary>
    public static bool IsNewer(string? remote, string? local)
    {
        int[] r = Parse(remote);
        int[] l = Parse(local);
        int length = Math.Max(r.Length, l.Length);

        for (int i = 0; i < length; i++)
        {
            int rv = i < r.Length ? r[i] : 0;
            int lv = i < l.Length ? l[i] : 0;
            if (rv != lv)
                return rv > lv;
        }

        return false;
    }
}
