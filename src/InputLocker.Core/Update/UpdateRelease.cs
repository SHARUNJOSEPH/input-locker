namespace InputLocker.Core.Update;

/// <summary>One GitHub release asset (name + download URL + server-computed digest, e.g. "sha256:…").</summary>
public sealed record ReleaseAsset(string Name, string DownloadUrl, string Digest = "");

/// <summary>Result of checking the latest GitHub release against the running build.</summary>
public sealed record UpdateRelease(
    string TagName,
    string LatestVersion,
    string CurrentVersion,
    bool HasUpdate,
    string ReleaseUrl,
    string ReleaseNotes,
    string DownloadUrl,
    string DownloadName,
    string Digest = "");

/// <summary>
/// Picks which release asset to download. The v1 release workflow publishes a standalone
/// <c>InputLocker.exe</c> and a <c>InputLocker-Windows-x64.zip</c>; a Setup installer may exist
/// from older releases. Priority: Setup .exe, then any .exe, then .msi, then a Windows .zip.
/// </summary>
public static class ReleaseAssetPicker
{
    public static ReleaseAsset? Pick(IEnumerable<ReleaseAsset> assets)
    {
        List<ReleaseAsset> list = assets.ToList();

        ReleaseAsset? setup = list.FirstOrDefault(a =>
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase));
        if (setup is not null)
            return setup;

        ReleaseAsset? exe = list.FirstOrDefault(a =>
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (exe is not null)
            return exe;

        ReleaseAsset? msi = list.FirstOrDefault(a =>
            a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
        if (msi is not null)
            return msi;

        return list.FirstOrDefault(a =>
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            (a.Name.Contains("windows", StringComparison.OrdinalIgnoreCase) ||
             a.Name.Contains("win64", StringComparison.OrdinalIgnoreCase)));
    }
}
