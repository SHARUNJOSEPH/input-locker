namespace InputLocker.Core.Settings;

/// <summary>
/// Validates the URLs the About window is allowed to open, so a link cannot be turned into a
/// shell-execute of an arbitrary scheme (e.g. <c>file:</c> or <c>javascript:</c>).
/// </summary>
public static class LinkPolicy
{
    private static readonly string[] AllowedHosts =
    {
        "github.com",
        "www.github.com",
        "linkedin.com",
        "www.linkedin.com",
    };

    /// <summary>True only for an absolute https URL on a known documentation/social host.</summary>
    public static bool IsAllowed(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (string host in AllowedHosts)
        {
            if (string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
