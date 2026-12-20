using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using InputLocker.Core.Settings;
using InputLocker.Core.Update;

// UseWindowsForms pulls in System.Windows.Forms via implicit usings, making these ambiguous.
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace InputLocker.App.UI;

/// <summary>
/// The About / credits window: app identity, project links, creator credit, version and license.
/// </summary>
/// <remarks>
/// Every link goes through <see cref="LinkPolicy.IsAllowed"/> before opening, so only https URLs
/// on the known GitHub/LinkedIn hosts can ever be launched.
/// </remarks>
public partial class AboutWindow : Window
{
    private readonly SettingsStore? _store;
    private readonly AppSettings? _settings;

    private UpdateRelease? _available;
    private bool _busy;
    private bool _loadingPreferences;

    public AboutWindow() : this(null, null)
    {
    }

    /// <param name="store">Persistence for the preferences toggles; null disables them.</param>
    /// <param name="settings">The live settings instance the app holds.</param>
    public AboutWindow(SettingsStore? store, AppSettings? settings)
    {
        _store = store;
        _settings = settings;

        InitializeComponent();

        string version = AboutInfo.FormatVersion(AppInfo.ResolveVersion());
        VersionBadgeText.Text = version;
        BuildText.Text = $"Current build: {version}";
        AppNameText.Text = AboutInfo.AppName;
        SubtitleText.Text = AboutInfo.Subtitle;
        DescriptionText.Text = AboutInfo.Description;
        CreatorNameText.Text = AboutInfo.CreatorName;
        CreatorTitleText.Text = AboutInfo.CreatorTitle;
        CreatorLocationText.Text = AboutInfo.CreatorLocation;
        OpenSourceNoticeText.Text = AboutInfo.OpenSourceNotice;
        CopyrightText.Text = AboutInfo.Copyright;

        LoadLogo();
        LoadPreferences();
    }

    private void LoadPreferences()
    {
        _loadingPreferences = true;
        try
        {
            bool hasSettings = _settings is not null;
            TelemetryCheck.IsEnabled = hasSettings;
            AutoCheckUpdatesCheck.IsEnabled = hasSettings;
            TelemetryCheck.IsChecked = _settings?.TelemetryEnabled == true;
            AutoCheckUpdatesCheck.IsChecked = _settings?.AutoCheckUpdates == true;
        }
        finally
        {
            _loadingPreferences = false;
        }
    }

    /// <summary>
    /// Persists the two About-owned preferences immediately (no Save button on this window),
    /// and copies them onto the live settings the running app holds.
    /// </summary>
    private void OnAboutPreferenceChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingPreferences || _settings is null || _store is null)
            return;

        _settings.TelemetryEnabled = TelemetryCheck.IsChecked == true;
        _settings.AutoCheckUpdates = AutoCheckUpdatesCheck.IsChecked == true;

        try
        {
            _store.Save(_settings);
        }
        catch (Exception)
        {
            // A failed write must not crash the About window; the toggle still applies live.
        }
    }

    private void LoadLogo()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/InputLocker;component/Assets/logo.png", UriKind.Absolute);
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = uri;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            LogoImage.Source = image;
        }
        catch (Exception)
        {
            // The logo is decorative; the window is complete without it.
            LogoImage.Visibility = Visibility.Collapsed;
        }
    }

    private void OnLinkClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key)
            return;

        string url = key switch
        {
            "repo" => AboutInfo.RepoUrl,
            "releases" => AboutInfo.ReleasesUrl,
            "issues" => AboutInfo.IssuesUrl,
            "linkedin" => AboutInfo.LinkedInUrl,
            "creator-github" => AboutInfo.CreatorGitHubUrl,
            _ => "",
        };

        if (!LinkPolicy.IsAllowed(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // A missing browser handler must not crash the elevated process.
        }
    }

    // ---- Software update ---------------------------------------------------

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        _busy = true;
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Visibility = Visibility.Visible;
        UpdateStatusText.Text = "Checking for updates…";
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        UpdateProgress.Visibility = Visibility.Collapsed;

        try
        {
            using var service = new UpdateService();
            string version = AppInfo.VersionString();
            UpdateRelease? release = await service.CheckForUpdateAsync(version, AppInfo.IsMicrosoftStore());

            if (release is null)
            {
                UpdateStatusText.Text = "Could not check for updates — offline or the release service is unreachable.";
                return;
            }

            if (AppInfo.IsMicrosoftStore())
            {
                UpdateStatusText.Text = "Updates are managed automatically by the Microsoft Store.";
                return;
            }

            _available = release;
            if (release.HasUpdate)
            {
                string notes = string.IsNullOrWhiteSpace(release.ReleaseNotes)
                    ? ""
                    : Environment.NewLine + Environment.NewLine + release.ReleaseNotes.Trim();

                UpdateStatusText.Text = $"Update available: v{release.LatestVersion} (you have v{version}).{notes}";
                InstallUpdateButton.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateStatusText.Text = $"You are up to date (v{version}).";
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Could not check for updates: {ex.Message}";
        }
        finally
        {
            _busy = false;
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _available is null || !_available.HasUpdate || string.IsNullOrWhiteSpace(_available.DownloadUrl))
            return;

        _busy = true;
        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.Value = 0;
        UpdateStatusText.Text = $"Downloading v{_available.LatestVersion}…";

        // Stage under ProgramData (administrators + SYSTEM can write; standard users only read)
        // so a non-elevated process of the same user cannot swap the file between download and
        // the elevated copy.
        string stagingDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "InputLocker", "updates");
        Directory.CreateDirectory(stagingDir);

        string extension = Path.GetExtension(_available.DownloadName);
        if (string.IsNullOrEmpty(extension))
            extension = ".exe";
        string stamp = DateTime.Now.Ticks.ToString();
        string downloaded = Path.Combine(stagingDir, $"InputLocker-Update-{stamp}{extension}");
        string scriptPath = Path.Combine(stagingDir, $"InputLocker-apply-update-{stamp}.bat");

        try
        {
            using var service = new UpdateService();
            var progress = new Progress<double>(p => UpdateProgress.Value = p);
            bool ok = await service.DownloadAsync(_available.DownloadUrl, downloaded, progress);

            if (!ok)
            {
                UpdateStatusText.Text = "Could not download the update. Try again when online.";
                return;
            }

            // Integrity gate: the downloaded bytes must match the sha256 digest GitHub's
            // release API reported for this asset. Missing/malformed digest or a mismatch
            // fails closed and the file is discarded.
            string actualHash = UpdateService.ComputeFileSha256(downloaded);
            if (!UpdateVerify.VerifyDigest(_available.Digest, actualHash))
            {
                try { File.Delete(downloaded); } catch (IOException) { }
                UpdateStatusText.Text =
                    "The downloaded update could not be verified (no valid digest, or the bytes " +
                    "differ from the release). Discarded — download manually from the GitHub release page.";
                return;
            }

            string targetExe = Environment.ProcessPath ?? "";
            if (string.IsNullOrWhiteSpace(targetExe))
            {
                UpdateStatusText.Text = "Could not locate this executable to replace.";
                return;
            }

            string script = UpdateApplyScript.Build(Environment.ProcessId, downloaded, targetExe, scriptPath);
            // ASCII is what cmd.exe can read reliably regardless of the system codepage.
            await File.WriteAllTextAsync(scriptPath, script, System.Text.Encoding.ASCII);

            UpdateStatusText.Text = "Installing update and restarting…";
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{scriptPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Could not install the update: {ex.Message}";
            _busy = false;
            CheckUpdatesButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = true;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}
