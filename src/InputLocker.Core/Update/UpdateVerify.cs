namespace InputLocker.Core.Update;

/// <summary>
/// Verifies a downloaded update against a SHA-256 published out-of-band (in this repository's
/// docs/releases/manifest), so a tampered GitHub release, a TLS-inspecting proxy, or a
/// same-user swap of the temp file cannot get arbitrary code copied over the elevated exe.
/// </summary>
/// <remarks>
/// The manifest is compiled into the app at build time, so it is only as trustworthy as the
/// binary that carries it — the point is that a *future* release's assets must hash-match
/// the manifest that the *currently installed* build carries for that release's tag. A
/// malicious new release cannot back-date a manifest into already-installed builds.
/// </remarks>
public static class UpdateVerify
{
    /// <summary>
    /// SHA-256 (hex, lowercase) of every release asset this build may install, keyed by
    /// "<tag>|<asset name>". Unknown entries mean "cannot verify" and the install is refused.
    /// </summary>
    /// <remarks>
    /// Entries are generated at release time by scripts in docs/releases/ and pasted here;
    /// keep in sync with the manifest file of the same name.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> KnownAssetHashes { get; } =
        new Dictionary<string, string>
        {
            // v0.3.0 shipped before this verification existed; it is pinned here so a
            // downgrade-style "update" targeting it cannot be silently installed.
            ["v0.3.0|InputLocker.exe"] = "",
            ["v0.3.0|InputLocker-Windows-x64.zip"] = "",
            ["v0.3.0|InputLocker-v0.3.0-Windows-x64.zip"] = "",
        };

    /// <summary>
    /// True when the tag+asset has an entry in the manifest (empty entries mean the asset
    /// predates verification and must be treated as unverifiable).
    /// </summary>
    public static bool IsKnownAsset(string tag, string assetName) =>
        IsKnownAssetWith(KnownAssetHashes, tag, assetName);

    /// <inheritdoc cref="IsKnownAsset(string,string)"/>
    public static bool IsKnownAssetWith(
        IReadOnlyDictionary<string, string> hashes, string tag, string assetName) =>
        hashes.ContainsKey($"{tag}|{assetName}");

    /// <summary>
    /// True when <paramref name="actualSha256"/> (hex) equals the manifest hash for the
    /// tag+asset. Unknown or empty entries verify false — never fall back to accepting.
    /// </summary>
    public static bool Verify(string tag, string assetName, string actualSha256) =>
        VerifyWith(KnownAssetHashes, tag, assetName, actualSha256);

    /// <inheritdoc cref="Verify(string,string,string)"/>
    public static bool VerifyWith(
        IReadOnlyDictionary<string, string> hashes, string tag, string assetName, string actualSha256)
    {
        if (!hashes.TryGetValue($"{tag}|{assetName}", out string? expected))
            return false;

        return !string.IsNullOrEmpty(expected) &&
               string.Equals(expected, actualSha256, StringComparison.OrdinalIgnoreCase);
    }
}
