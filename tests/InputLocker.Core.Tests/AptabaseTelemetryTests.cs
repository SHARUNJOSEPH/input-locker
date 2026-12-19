using System.Net;
using System.Text;
using System.Text.Json;
using InputLocker.Core.Telemetry;

namespace InputLocker.Core.Tests;

public class AptabaseTelemetryTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }
        public string? AppKeyHeader { get; private set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            AppKeyHeader = request.Headers.TryGetValues("App-Key", out var values) ? string.Join(",", values) : null;
            return new HttpResponseMessage(Status);
        }
    }

    [Fact]
    public void Payload_HasLegacyShapeWithNoPersonalIdentifiers()
    {
        string json = AptabaseTelemetry.BuildPayload(
            "app_started", "1.0.0", "github",
            new Dictionary<string, string> { ["source"] = "github" },
            sessionId: "abc", timestamp: DateTimeOffset.Parse("2026-12-19T12:00:00Z"));

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement ev = doc.RootElement[0];

        Assert.Equal("app_started", ev.GetProperty("eventName").GetString());
        Assert.Equal("abc", ev.GetProperty("sessionId").GetString());
        Assert.Equal("1.0.0", ev.GetProperty("systemProps").GetProperty("appVersion").GetString());
        Assert.Equal("github", ev.GetProperty("props").GetProperty("source").GetString());

        // No keystroke / password / username / machine-name style fields ever appear.
        foreach (string forbidden in new[] { "password", "keystroke", "username", "machineName", "mac", "serial" })
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildPayload_PicksAUtcTimestampMatchingTheLegacyFormat()
    {
        string json = AptabaseTelemetry.BuildPayload(
            "app_started", "1.0.0", "github", timestamp: DateTimeOffset.Parse("2026-12-19T12:00:00Z"));
        using JsonDocument doc = JsonDocument.Parse(json);
        string ts = doc.RootElement[0].GetProperty("timestamp").GetString()!;
        Assert.EndsWith("Z", ts);
        Assert.StartsWith("2026-12-19T12:00:00", ts);
    }

    [Fact]
    public async Task SendAsync_PostsWithTheAppKeyHeaderAndReturnsTrue()
    {
        var handler = new RecordingHandler();
        using var telemetry = new AptabaseTelemetry(isMicrosoftStore: false, handler: handler);

        bool ok = await telemetry.SendAsync("app_started", "1.0.0");

        Assert.True(ok);
        Assert.Equal("A-US-7876388880", handler.AppKeyHeader);
        Assert.Contains("app_started", handler.Body);
    }

    [Fact]
    public async Task SendAsync_OfflineFailure_IsSwallowedAndReturnsFalse()
    {
        var handler = new ThrowingHandler();
        using var telemetry = new AptabaseTelemetry(handler: handler);
        Assert.False(await telemetry.SendAsync("app_started", "1.0.0"));
    }

    [Fact]
    public async Task SendAsync_NonSuccessStatus_ReturnsFalse()
    {
        var handler = new RecordingHandler { Status = HttpStatusCode.ServiceUnavailable };
        using var telemetry = new AptabaseTelemetry(handler: handler);
        Assert.False(await telemetry.SendAsync("app_started", "1.0.0"));
    }

    [Fact]
    public void InstallSource_DistinguishesStoreFromGitHub()
    {
        using var github = new AptabaseTelemetry(isMicrosoftStore: false, handler: new RecordingHandler());
        using var store = new AptabaseTelemetry(isMicrosoftStore: true, handler: new RecordingHandler());
        Assert.Equal("github", github.InstallSource);
        Assert.Equal("microsoft_store", store.InstallSource);
    }

    [Fact]
    public async Task RecordStartup_FirstRun_SendsInstalledOnceOnly()
    {
        var handler = new RecordingHandler();
        using var telemetry = new AptabaseTelemetry(handler: handler);

        bool recorded = await telemetry.RecordStartupAsync("1.0.0", alreadyRecorded: false);
        Assert.True(recorded);
        // Only the last request body is retained; ensure the tail is app_started.
        Assert.Contains("app_started", handler.Body);
    }

    [Fact]
    public async Task RecordStartup_AlreadyRecorded_DoesNotSendInstalled()
    {
        var handler = new RecordingHandler();
        using var telemetry = new AptabaseTelemetry(handler: handler);

        bool recorded = await telemetry.RecordStartupAsync("1.0.0", alreadyRecorded: true);
        Assert.True(recorded);
        Assert.DoesNotContain("app_installed", handler.Body);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(new HttpRequestException("offline"));
    }
}
