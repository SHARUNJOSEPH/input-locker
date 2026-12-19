namespace InputLocker.Core.Settings;

/// <summary>
/// Static credits, links and copy shown on the About / credits window. Carried over from the
/// legacy app's About modal.
/// </summary>
public static class AboutInfo
{
    public const string AppName = "Input Locker";
    public const string Subtitle = "AV Staging Lock & Input Interception";
    public const string Description =
        "A high-performance Windows staging & live AV lock screen utility engineered to " +
        "intercept keyboard and mouse input while keeping background rendering engines " +
        "running safely.";

    public const string CreatorName = "Joseph Sharun";
    public const string CreatorTitle = "Software Engineer & AV Tech Creator";
    public const string CreatorLocation = "Chennai, India";

    public const string RepoUrl = "https://github.com/SHARUNJOSEPH/input-locker";
    public const string ReleasesUrl = RepoUrl + "/releases";
    public const string IssuesUrl = RepoUrl + "/issues";
    public const string LinkedInUrl = "https://www.linkedin.com/in/joseph-sharun/";
    public const string CreatorGitHubUrl = "https://github.com/SHARUNJOSEPH";

    public const string LicenseName = "MIT License";
    public const string Copyright = "© 2026 Joseph Sharun • MIT License";
    public const string OpenSourceNotice =
        "Input Locker is free and open source software released under the MIT License. " +
        "You are welcome to inspect, modify and redistribute it.";

    /// <summary>Formats an assembly version as the short display form, e.g. "v0.3.0".</summary>
    public static string FormatVersion(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);

        string text = $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
        if (version.Revision > 0)
            text += $".{version.Revision}";

        return "v" + text;
    }
}
