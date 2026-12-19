using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using InputLocker.Core.Settings;

namespace InputLocker.Core.Telemetry;

/// <summary>
/// Anonymous, privacy-compliant usage telemetry for Input Locker (Aptabase).
/// </summary>
/// <remarks>
/// <para>
/// Mirrors the legacy Python app's <c>telemetry.py</c>: no personal identifiers (no IP logging
/// by the app, no MAC/hardware serials, no usernames, no keystrokes), identifies the install
/// source (<c>github</c> / <c>microsoft_store</c>), runs off the UI thread with a short timeout,
/// and is offline-safe (all failures are swallowed).
/// </para>
/// <para>
/// Opt-out through <see cref="AppSettings.TelemetryEnabled"/>. The App key is compiled in and
/// identifies the app, not the user; it is sent as the <c>App-Key</c> header exactly as the
/// overseer expects.
/// </para>
/// </remarks>
public sealed class AptabaseTelemetry : IDisposable
{
    /// <summary>Aptabase app key for Input Locker (identifies the app, not a user).</summary>
    public const string AppKey = "A-US-7876388880";

    public const string Endpoint = "https://us.aptabase.com/api/v0/events";

    private readonly HttpClient _http;
    private readonly bool _isMicrosoftStore;

    public AptabaseTelemetry(bool isMicrosoftStore = false, HttpMessageHandler? handler = null)
    {
        _isMicrosoftStore = isMicrosoftStore;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(3.5);
        _http.DefaultRequestHeaders.Add("App-Key", AppKey);
    }

    /// <summary>Install source label: "microsoft_store" inside an MSIX container, else "github".</summary>
    public string InstallSource => _isMicrosoftStore ? "microsoft_store" : "github";

    /// <summary>
    /// Builds the Aptabase event JSON payload. Pure and testable; the timestamp uses the current
    /// UTC time and the session id is a fresh random GUID per dispatch (matching the legacy app).
    /// </summary>
    public static string BuildPayload(
        string eventName,
        string version,
        string installSource,
        IReadOnlyDictionary<string, string>? props = null,
        string? sessionId = null,
        DateTimeOffset? timestamp = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        var eventObj = new Dictionary<string, object?>
        {
            ["timestamp"] = (timestamp ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'"),
            ["sessionId"] = sessionId ?? Guid.NewGuid().ToString(),
            ["eventName"] = eventName,
            ["systemProps"] = new Dictionary<string, object?>
            {
                ["locale"] = "en-US",
                ["osName"] = "Windows",
                ["osVersion"] = Environment.OSVersion.Version.ToString(),
                ["deviceModel"] = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "x64",
                ["isDebug"] = false,
                ["appVersion"] = version,
                ["sdkVersion"] = $"input-locker@{version}",
            },
            ["props"] = props ?? new Dictionary<string, string>(),
        };

        return JsonSerializer.Serialize(new[] { eventObj });
    }

    /// <summary>
    /// Sends one event asynchronously. Fire-and-forget from the caller; all errors are swallowed
    /// so telemetry can never crash or slow the app. Never throws.
    /// </summary>
    public async Task<bool> SendAsync(string eventName, string version, IReadOnlyDictionary<string, string>? props = null)
    {
        try
        {
            string payload = BuildPayload(eventName, version, InstallSource, props);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await _http.PostAsync(Endpoint, content).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Records startup telemetry: a one-time <c>app_installed</c> ping on first run and an
    /// <c>app_started</c> event each launch. Returns the updated InstallRecorded flag.
    /// </summary>
    /// <remarks>
    /// The network calls are awaited only inside the caller's background task; nothing here
    /// blocks startup or the UI thread.
    /// </remarks>
    public async Task<bool> RecordStartupAsync(string version, bool alreadyRecorded)
    {
        bool recorded = alreadyRecorded;

        if (!alreadyRecorded)
        {
            bool installedSent = await SendAsync(
                "app_installed",
                version,
                new Dictionary<string, string> { ["source"] = InstallSource }).ConfigureAwait(false);
            if (installedSent)
                recorded = true;
        }

        await SendAsync(
            "app_started",
            version,
            new Dictionary<string, string> { ["source"] = InstallSource }).ConfigureAwait(false);

        return recorded;
    }

    public void Dispose() => _http.Dispose();
}
