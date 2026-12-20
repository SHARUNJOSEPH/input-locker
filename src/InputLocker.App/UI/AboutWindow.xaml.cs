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

        // Render whatever the app-lifetime update session currently holds (a download may be
        // in flight from a previous About window), and follow its changes while we are open.
        RenderUpdateState(UpdateSession.State);
        UpdateSession.Changed += OnUpdateSessionChanged;
        Closed += (_, _) => UpdateSession.Changed -= OnUpdateSessionChanged;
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
    // The update state lives in UpdateSession (app-lifetime), not on this window, so closing
    // About mid-download does not lose the in-flight progress: reopening shows the running
    // download instead of offering "Check for Updates" again.

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e) => _ = UpdateSession.CheckAsync();

    private void OnInstallUpdateClick(object sender, RoutedEventArgs e) => _ = UpdateSession.InstallAsync();

    private void OnUpdateSessionChanged() => RenderUpdateState(UpdateSession.State);

    private void RenderUpdateState(UpdateState state)
    {
        UpdateState current = state;
        bool inFlight = current.Phase is UpdatePhase.Checking or UpdatePhase.Downloading
            or UpdatePhase.Verifying or UpdatePhase.Installing;

        CheckUpdatesButton.IsEnabled = !inFlight;
        InstallUpdateButton.IsEnabled = !inFlight;
        UpdateProgress.Visibility = Visibility.Collapsed;
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        UpdateStatusText.Visibility = Visibility.Visible;

        switch (current.Phase)
        {
            case UpdatePhase.Idle:
                UpdateStatusText.Visibility = Visibility.Collapsed;
                break;

            case UpdatePhase.Checking:
                UpdateStatusText.Text = "Checking for updates…";
                break;

            case UpdatePhase.UpToDate:
            case UpdatePhase.StoreManaged:
            case UpdatePhase.Error:
                UpdateStatusText.Text = current.Message;
                break;

            case UpdatePhase.Available:
                UpdateStatusText.Text = DescribeAvailable(current);
                InstallUpdateButton.Visibility = Visibility.Visible;
                break;

            case UpdatePhase.Downloading:
                UpdateStatusText.Text = DownloadingText(current);
                UpdateProgress.Visibility = Visibility.Visible;
                UpdateProgress.Value = current.Progress;
                break;

            case UpdatePhase.Verifying:
                UpdateStatusText.Text = "Verifying the download…";
                break;

            case UpdatePhase.Installing:
                UpdateStatusText.Text = "Installing update and restarting…";
                break;
        }
    }

    private static string DescribeAvailable(UpdateState state)
    {
        string version = AppInfo.VersionString();
        UpdateRelease release = state.Release!;
        string notes = string.IsNullOrWhiteSpace(release.ReleaseNotes)
            ? ""
            : Environment.NewLine + Environment.NewLine + release.ReleaseNotes.Trim();
        return $"Update available: v{release.LatestVersion} (you have v{version}).{notes}";
    }

    private static string DownloadingText(UpdateState state)
    {
        string percent = $"{Math.Round(state.Progress * 100):0}%";
        return $"Downloading v{state.Release?.LatestVersion}… {percent}";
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
