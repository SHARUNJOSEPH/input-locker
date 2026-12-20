using System.Net;
using System.Text;
using InputLocker.Core.Update;

namespace InputLocker.Core.Tests;

public class UpdateServiceTests
{
    private const string LatestJson = """
    {
      "tag_name": "v0.3.1",
      "html_url": "https://github.com/SHARUNJOSEPH/input-locker/releases/tag/v0.3.1",
      "body": "Fix stuff",
      "assets": [
        { "name": "InputLocker-Windows-x64.zip", "browser_download_url": "https://example.invalid/zip", "digest": "sha256:aaaa" },
        { "name": "InputLocker.exe", "browser_download_url": "https://example.invalid/exe", "digest": "sha256:bbbb" }
      ]
    }
    """;

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _json;
        public StubHandler(string json) => _json = json;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_json, Encoding.UTF8, "application/json"),
            });
    }

    [Fact]
    public async Task Check_NewerRelease_ReportsUpdateAndPicksTheExe()
    {
        using var svc = new UpdateService(handler: new StubHandler(LatestJson));
        UpdateRelease? rel = await svc.CheckForUpdateAsync("0.3.0");

        Assert.NotNull(rel);
        Assert.True(rel!.HasUpdate);
        Assert.Equal("0.3.1", rel.LatestVersion);
        Assert.EndsWith(".exe", rel.DownloadName);
        Assert.Equal("https://example.invalid/exe", rel.DownloadUrl);
        Assert.Equal("sha256:bbbb", rel.Digest);
    }

    [Fact]
    public async Task Check_SameVersion_NoUpdate()
    {
        using var svc = new UpdateService(handler: new StubHandler(LatestJson));
        UpdateRelease? rel = await svc.CheckForUpdateAsync("0.3.1");

        Assert.NotNull(rel);
        Assert.False(rel!.HasUpdate);
        Assert.Equal("", rel.DownloadUrl);
    }

    [Fact]
    public async Task Check_StoreInstall_NoDownloadOffered()
    {
        using var svc = new UpdateService(handler: new StubHandler(LatestJson));
        UpdateRelease? rel = await svc.CheckForUpdateAsync("0.3.0", isMicrosoftStore: true);

        Assert.NotNull(rel);
        Assert.False(rel!.HasUpdate);
        Assert.Equal("", rel.DownloadUrl);
    }

    [Fact]
    public async Task Check_Offline_ReturnsNull()
    {
        using var svc = new UpdateService(handler: new ThrowingHandler());
        Assert.Null(await svc.CheckForUpdateAsync("0.3.0"));
    }

    [Fact]
    public void AssetPicker_PrefersSetupThenExeThenZip()
    {
        var assets = new[]
        {
            new ReleaseAsset("InputLocker-Windows-x64.zip", "u/zip"),
            new ReleaseAsset("InputLocker.exe", "u/exe"),
            new ReleaseAsset("InputLocker-Setup-v0.2.12.exe", "u/setup"),
        };
        Assert.Equal("u/setup", ReleaseAssetPicker.Pick(assets)!.DownloadUrl);
        Assert.Equal("u/exe", ReleaseAssetPicker.Pick(assets.Where(a => a.Name != "InputLocker-Setup-v0.2.12.exe"))!.DownloadUrl);
        Assert.Equal("u/zip", ReleaseAssetPicker.Pick(assets.Where(a => a.Name.EndsWith(".zip")))!.DownloadUrl);
    }

    [Fact]
    public async Task Download_RejectsNonHttps()
    {
        using var svc = new UpdateService(handler: new StubHandler("{}"));
        Assert.False(await svc.DownloadAsync("http://example.invalid/exe", Path.GetTempFileName()));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(new HttpRequestException("offline"));
    }
}
