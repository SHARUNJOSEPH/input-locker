using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace InputLocker.Core.Update;

/// <summary>
/// Checks GitHub Releases for a newer Input Locker build and downloads it.
/// </summary>
/// <remarks>
/// <para>
/// HTTPS only, and only on GitHub-owned release hosts (<see cref="DownloadGuard"/>): the
/// automatic redirect handler is disabled so an https→http or cross-host redirect hop
/// cannot bypass the scheme/host checks. Offline failures return null (never throw, never
/// block the app). Store installs are told "managed by Microsoft Store" and offer no
/// download. Strictly newer versions only.
/// </para>
/// <para>
/// Downloads carry no built-in integrity proof, so the caller must verify the file (e.g.
/// against a hash published out-of-band) before executing it — see
/// <see cref="ComputeFileSha256"/> and <c>UpdateVerify"/>.
/// </para>
/// </remarks>
public sealed class UpdateService : IDisposable
{
    public const string DefaultRepo = "SHARUNJOSEPH/input-locker";

    /// <summary>Maximum redirects followed, each re-validated against <see cref="DownloadGuard"/>.</summary>
    private const int MaxRedirects = 5;

    private readonly HttpClient _http;
    private readonly string _repo;

    public UpdateService(string repo = DefaultRepo, HttpMessageHandler? handler = null)
    {
        _repo = repo;
        // AllowAutoRedirect must stay off: the default handler follows cross-host and
        // https→http redirects, which would defeat DownloadGuard's per-URL validation.
        // A null handler maps to the platform default via HttpClientHandler, so wrap one
        // level down and never pass null to the delegating handler.
        HttpMessageHandler inner = handler ?? new HttpClientHandler();
        _http = new HttpClient(new NoCrossHostRedirectHandler(inner), disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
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
                    string digest = a.TryGetProperty("digest", out JsonElement dg) ? dg.GetString() ?? "" : "";
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(dl))
                        assets.Add(new ReleaseAsset(name, dl, digest));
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
                asset?.Name ?? "",
                asset?.Digest ?? "");
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Downloads <paramref name="downloadUrl"/> to <paramref name="destination"/>. The URL and
    /// every redirect hop must pass <see cref="DownloadGuard"/> (https + GitHub release host).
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
            if (!DownloadGuard.IsAllowedUrl(downloadUrl))
                return false;

            using HttpResponseMessage response =
                await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return false;

            long total = response.Content.Headers.ContentLength ?? 0;
            await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);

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

    /// <summary>SHA-256 of a file, hex-encoded. For verifying a download against a published hash.</summary>
    public static string ComputeFileSha256(string path)
    {
        using FileStream stream = File.OpenRead(path);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// Wraps an inner handler and replaces automatic redirect following with a guarded loop:
    /// every Location hop is re-validated against <see cref="DownloadGuard"/> (https scheme +
    /// GitHub release host) before being followed, so a redirect cannot downgrade the transport
    /// or jump to an attacker-controlled host.
    /// </summary>
    private sealed class NoCrossHostRedirectHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            int hops = 0;
            while (response.StatusCode is HttpStatusCode.Redirect
                       or HttpStatusCode.RedirectMethod
                       or HttpStatusCode.RedirectKeepVerb
                   && response.Headers.Location is not null)
            {
                if (++hops > MaxRedirects)
                {
                    response.Dispose();
                    throw new HttpRequestException("Too many update-download redirects.");
                }

                Uri next = response.Headers.Location;
                if (!next.IsAbsoluteUri)
                    next = new Uri(request.RequestUri!, next);

                if (!DownloadGuard.IsAllowedUrl(next.AbsoluteUri))
                {
                    response.Dispose();
                    throw new HttpRequestException(
                        $"Update download redirected to a disallowed host ('{next.Host}').");
                }

                using HttpRequestMessage follow = new(HttpMethod.Get, next);
                HttpResponseMessage previous = response;
                response = await base.SendAsync(follow, cancellationToken).ConfigureAwait(false);
                previous.Dispose();
            }

            return response;
        }
    }
}
