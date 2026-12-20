using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using InputLocker.Core.Update;

namespace InputLocker.App.UI;

/// <summary>Where the updater is in its lifecycle.</summary>
internal enum UpdatePhase
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Verifying,
    Installing,
    StoreManaged,
    Error,
}

/// <summary>Snapshot of the updater state, rendered by the About window.</summary>
internal sealed record UpdateState(
    UpdatePhase Phase,
    UpdateRelease? Release = null,
    double Progress = 0,
    string Message = "");

/// <summary>
/// App-lifetime update session. The About window is created fresh each time it opens, so
/// the download state must outlive the window: closing About mid-download no longer loses
/// the in-flight progress, and reopening About shows it instead of offering a new check.
/// </summary>
internal static class UpdateSession
{
    private static UpdateState _state = new(UpdatePhase.Idle);

    public static UpdateState State => _state;

    /// <summary>Raised on the UI thread whenever <see cref="State"/> changes.</summary>
    public static event Action? Changed;

    private static bool IsInFlight =>
        _state.Phase is UpdatePhase.Checking or UpdatePhase.Downloading
            or UpdatePhase.Verifying or UpdatePhase.Installing;

    private static void Set(UpdateState state)
    {
        _state = state;
        Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            Changed?.Invoke();
        else
            dispatcher.BeginInvoke(() => Changed?.Invoke());
    }

    /// <summary>Checks GitHub Releases for a newer build. No-op while an operation is in flight.</summary>
    public static async Task CheckAsync()
    {
        if (IsInFlight)
            return;

        Set(new UpdateState(UpdatePhase.Checking));

        try
        {
            using var service = new UpdateService();
            string version = AppInfo.VersionString();
            UpdateRelease? release = await service.CheckForUpdateAsync(version, AppInfo.IsMicrosoftStore());

            if (release is null)
            {
                Set(new UpdateState(UpdatePhase.Error,
                    Message: "Could not check for updates — offline or the release service is unreachable."));
                return;
            }

            if (AppInfo.IsMicrosoftStore())
            {
                Set(new UpdateState(UpdatePhase.StoreManaged,
                    Message: "Updates are managed automatically by the Microsoft Store."));
                return;
            }

            if (!release.HasUpdate)
            {
                Set(new UpdateState(UpdatePhase.UpToDate,
                    Release: release,
                    Message: $"You are up to date (v{version})."));
                return;
            }

            Set(new UpdateState(UpdatePhase.Available, Release: release));
        }
        catch (Exception ex)
        {
            Set(new UpdateState(UpdatePhase.Error, Message: $"Could not check for updates: {ex.Message}"));
        }
    }

    /// <summary>
    /// Downloads, verifies and installs the available update. Survives the About window closing.
    /// No-op unless an update is available and nothing is in flight.
    /// </summary>
    public static async Task InstallAsync()
    {
        UpdateState current = _state;
        if (IsInFlight || current.Phase != UpdatePhase.Available
            || current.Release is null || !current.Release.HasUpdate
            || string.IsNullOrWhiteSpace(current.Release.DownloadUrl))
            return;

        UpdateRelease release = current.Release;
        Set(new UpdateState(UpdatePhase.Downloading, Release: release, Progress: 0));

        string stagingDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "InputLocker", "updates");
        Directory.CreateDirectory(stagingDir);

        string extension = Path.GetExtension(release.DownloadName);
        if (string.IsNullOrEmpty(extension))
            extension = ".exe";
        string stamp = DateTime.Now.Ticks.ToString();
        string downloaded = Path.Combine(stagingDir, $"InputLocker-Update-{stamp}{extension}");
        string scriptPath = Path.Combine(stagingDir, $"InputLocker-apply-update-{stamp}.bat");

        try
        {
            using var service = new UpdateService();
            var progress = new Progress<double>(p =>
                Set(new UpdateState(UpdatePhase.Downloading, Release: release, Progress: p)));
            bool ok = await service.DownloadAsync(release.DownloadUrl, downloaded, progress);

            if (!ok)
            {
                Set(new UpdateState(UpdatePhase.Error, Release: release,
                    Message: "Could not download the update. Try again when online."));
                return;
            }

            Set(new UpdateState(UpdatePhase.Verifying, Release: release));

            // Integrity gate: the downloaded bytes must match the sha256 digest GitHub's
            // release API reported for this asset. Missing/malformed digest or a mismatch
            // fails closed and the file is discarded.
            string actualHash = UpdateService.ComputeFileSha256(downloaded);
            if (!UpdateVerify.VerifyDigest(release.Digest, actualHash))
            {
                try { File.Delete(downloaded); } catch (IOException) { }
                Set(new UpdateState(UpdatePhase.Error, Release: release,
                    Message: "The downloaded update could not be verified (no valid digest, or the bytes " +
                             "differ from the release). Discarded — download manually from the GitHub release page."));
                return;
            }

            string targetExe = Environment.ProcessPath ?? "";
            if (string.IsNullOrWhiteSpace(targetExe))
            {
                Set(new UpdateState(UpdatePhase.Error, Release: release,
                    Message: "Could not locate this executable to replace."));
                return;
            }

            Set(new UpdateState(UpdatePhase.Installing, Release: release));

            string script = UpdateApplyScript.Build(Environment.ProcessId, downloaded, targetExe, scriptPath);
            // ASCII is what cmd.exe can read reliably regardless of the system codepage.
            await File.WriteAllTextAsync(scriptPath, script, System.Text.Encoding.ASCII);

            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{scriptPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Set(new UpdateState(UpdatePhase.Error, Release: release,
                Message: $"Could not install the update: {ex.Message}"));
        }
    }
}
