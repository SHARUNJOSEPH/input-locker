using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace InputLocker.Core.Update;

/// <summary>
/// Checks GitHub Releases for a newer Input Locker build and downloads it.
/// </summary>
/// <remarks>
/// HTTPS only; offline failures return null (never throw, never block the app). Store installs
/// are told "managed by Microsoft Store" and offer no download. Strictly newer versions only.
/// </remarks>
public sealed class UpdateService : IDisposable
{
    public const string DefaultRepo = "SHARUNJOSEPH/input-locker";

    private readonly HttpClient _http;
    private readonly string _repo;

    public UpdateService(string repo = DefaultRepo, HttpMessageHandler? handler = null)
    {
        _repo = repo;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(15);
        _http.DefaultRequestHeaders.Add("Accept", "application/vnd.github.v3+json");
    }

    /// <summary>Latest release API endpoint for the configured repo.</summary>
    public string Endpoint => $"https://api.github.com/repos/{_repo}/releases/latest";

    /// <summary>
    /// Checks the latest release. Returns null when offline / the request fails. Never throws.
    /// </summary>
    public async Task<UpdateRelease?> CheckForUpdateAsync(string currentVersion, bool isMicrosoftStore = false)
    {
        if (isMicrosoftStore)
        {
            return new UpdateRelease(currentVersion, currentVersion, currentVersion, false, "", "", "", "");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
            request.Headers.Add("User-Agent", $"InputLocker/{currentVersion}");

            using HttpResponseMessage response = await _http.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out JsonElement tagEl) ? tagEl.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(tag))
                return null;

            Regex digits = new(@"\d+(\.\d+)+");
            Match m = digits.Match(tag);
            string latest = m.Success ? m.Value : tag.TrimStart('v', 'V');

            string releaseUrl = root.TryGetProperty("html_url", out JsonElement urlEl)
                ? urlEl.GetString() ?? "" : $"https://github.com/{_repo}/releases/latest";
            string notes = root.TryGetProperty("body", out JsonElement bodyEl) ? bodyEl.GetString() ?? "" : "";

            bool hasUpdate = SemanticVersion.IsNewer(latest, currentVersion);

            ReleaseAsset? asset = null;
            if (hasUpdate && root.TryGetProperty("assets", out JsonElement assetsEl) &&
                assetsEl.ValueKind == JsonValueKind.Array)
            {
                var assets = new List<ReleaseAsset>();
                foreach (JsonElement a in assetsEl.EnumerateArray())
                {
                    string name = a.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                    string dl = a.TryGetProperty("browser_download_url", out JsonElement d) ? d.GetString() ?? "" : "";
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(dl))
                        assets.Add(new ReleaseAsset(name, dl));
                }

                asset = ReleaseAssetPicker.Pick(assets);
            }

            return new UpdateRelease(
                tag,
                latest,
                currentVersion,
                hasUpdate,
                releaseUrl,
                notes,
                asset?.DownloadUrl ?? "",
                asset?.Name ?? "");
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Downloads <paramref name="downloadUrl"/> (https only) to <paramref name="destination"/>.
    /// <paramref name="progress"/> receives 0..1. Returns true on success. Never throws.
    /// </summary>
    public async Task<bool> DownloadAsync(
        string downloadUrl,
        string destination,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out Uri? uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return false;

            using HttpResponseMessage response =
                await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return false;

            long total = response.Content.Headers.ContentLength ?? 0;
            await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using FileStream output = new(destination, FileMode.Create, FileAccess.Write, FileShare.None);

            byte[] buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                received += read;
                if (total > 0)
                    progress?.Report(Math.Clamp((double)received / total, 0.0, 1.0));
            }

            progress?.Report(1.0);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose() => _http.Dispose();
}
