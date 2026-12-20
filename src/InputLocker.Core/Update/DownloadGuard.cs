namespace InputLocker.Core.Update;

/// <summary>
/// Restricts update downloads to https URLs on GitHub-owned release hosts, so a tampered
/// release manifest cannot redirect the elevated updater at an arbitrary host, and the
/// scheme check cannot be defeated by an https→http redirect hop.
/// </summary>
public static class DownloadGuard
{
    private static readonly string[] AllowedHosts =
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    };

    /// <summary>True only for an absolute https URL whose host is exactly a GitHub release host.</summary>
    public static bool IsAllowedUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (string host in AllowedHosts)
        {
            // Uri.Host is already normalized (no port tricks change the host comparison; a
            // port is irrelevant to host identity). Exact comparison rejects lookalikes
            // like "github.com.attacker.example.com".
            if (string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
