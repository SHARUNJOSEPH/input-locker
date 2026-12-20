namespace InputLocker.Core.Update;

/// <summary>
/// Verifies a downloaded update against the SHA-256 digest GitHub's release API reports for
/// the asset (<c>assets[].digest</c>, e.g. <c>sha256:…</c>).
/// </summary>
/// <remarks>
/// <para>
/// The digest is computed server-side by GitHub and returned over the same TLS-protected API
/// call that lists the release. Checking the downloaded bytes against it catches a swapped or
/// corrupted download (a same-user non-elevated process replacing the temp file, a proxy
/// mutating the body) — the bytes actually written must match what the API said the asset is.
/// </para>
/// <para>
/// It does <b>not</b> defend against a compromised GitHub account or a malicious maintainer:
/// they control both the digest and the asset. That threat is out of scope for a self-update
/// from your own release — the only real answer there is code-signing the release, which this
/// project does not have. What this check does prevent is any *third party* on the path from
/// swapping the file between "listed" and "stored".
/// </para>
/// <para>
/// Missing, empty or malformed digests fail closed. Assets uploaded before GitHub introduced
/// the digest field have none — such a release simply cannot be auto-installed; the UI falls
/// back to the manual download link.
/// </para>
/// </remarks>
public static class UpdateVerify
{
    private const string Prefix = "sha256:";

    /// <summary>
    /// True when <paramref name="actualSha256"/> (hex) equals the hash portion of
    /// <paramref name="expectedDigest"/> (e.g. "sha256:abcd…"). Missing, non-sha256 or
    /// malformed digests verify false — never fall back to accepting.
    /// </summary>
    public static bool VerifyDigest(string? expectedDigest, string? actualSha256)
    {
        if (string.IsNullOrWhiteSpace(expectedDigest) || string.IsNullOrWhiteSpace(actualSha256))
            return false;

        if (!expectedDigest.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        string expected = expectedDigest[Prefix.Length..].Trim();
        string actual = actualSha256.Trim();

        if (expected.Length != 64 || actual.Length != 64)
            return false;
        if (!IsHex(expected) || !IsHex(actual))
            return false;

        return string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHex(string value)
    {
        foreach (char c in value)
        {
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex)
                return false;
        }

        return true;
    }
}
