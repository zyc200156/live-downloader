using System.Net.Http;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static partial class WebSessionChecks
{
    private sealed class Media(RecordingOrigin signal, HttpClient client) : HttpMessageHandler
    {
        public int Fragments;
        public int Flv;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.True(!request.Headers.Contains("Cookie") && request.Headers.Authorization == null &&
                !request.Headers.ToString().Contains("demo-only") && !request.Headers.ToString().Contains(AccountChecks.Dummy),
                "no account data on any media request");
            if (request.RequestUri!.Host.EndsWith(".bilivideo.com", StringComparison.Ordinal))
                Assert.True(request.Headers.Referrer?.AbsoluteUri == Room, "first-party page referrer");
            string name = Path.GetFileName(request.RequestUri.AbsolutePath);
            if (name.EndsWith(".m3u8")) name = "media.m3u8";
            else if (name.EndsWith(".flv")) { name = "test.flv"; Flv++; }
            else if (name.EndsWith(".m4s")) Fragments++;
            else if (name != "init.mp4") throw new InvalidOperationException("unexpected media");
            var response = await client.GetAsync(new Uri(signal.Input.Address, "/" + name), token);
            response.RequestMessage = request;
            return response;
        }
    }

    private static async Task RecordAsync(string folder, string tools, IStreamProbe browser, LinkInput bili,
        LinkInput dy, LinkInput ks, LinkInput tc, AccountStore accounts)
    {
        await using var signal = new RecordingOrigin(folder, tools) { Fragmented = true };
        await signal.PrepareAsync();
        await signal.PrepareFragmentedAvcAsync();
        using var loopback = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false });
        using var source = new Media(signal, loopback);
        using var transport = new HttpClient(source);
        var site = accounts.Import(AccountImport.FromText(AccountChecks.FileHeader +
            AccountChecks.SiteRow.Replace("youtube.com", "twitch.tv")), false);
        var another = Link("https://www.twitch.tv/synthetic").WithAccount(site);
        var listing = WebsiteChecks.Json.Replace("\"height\":1080,\"width\":1920,\"fps\":60",
            "\"height\":180,\"width\":320,\"fps\":25");
        IStreamProbe fallback = new FakeProbe((input, _) =>
            Task.FromResult(ProbeReader.Read(listing, "", 0, input)));
        var store = new HistoryStore(Path.Combine(folder, "history"));
        var log = new SessionLog();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        foreach (var input in new[] { bili, dy, ks, tc, another })
        {
            var probe = input == another ? fallback : browser;
            var recorder = new Recorder(probe, tools) { MediaClient = transport };
            var info = await probe.InspectAsync(input, limit.Token);
            Assert.True(info.Preview?.Title != null && info.Title == null && info.Formats?.Count >= 2, "active room preview");
            foreach (var format in info.Formats!.DistinctBy(f => f.Container))
            {
                // Each fixture is a fresh broadcast. The origin ends a playlist once its first segment has been served.
                signal.Requests.Clear();
                var preflight = await recorder.CheckAsync(input, format, limit.Token);
                Assert.True(preflight.CanStart, $"{input.Account!.Site} {format.Container} {preflight.Explanation}");
                var request = new RecordingRequest(input, "授权直播 #01", format, folder, RecordingContainer.Mkv,
                    StartPoint.Current, TimeSpan.FromSeconds(3)) { Log = log.ForTask() };
                var (recording, saved) = await store.RecordAsync(recorder, request, new Progress<RecordingProgress>(), limit.Token);
                Assert.True(saved && recording.Playable && recording.Duration.TotalSeconds is > 2.5 and < 3.6 &&
                    !recording.FilePath!.Contains(info.Preview!.Title!), $"{input.Account!.Site} {format.Container} {recording.Message}");
                await signal.DecodeAsync(recording.FilePath!);
            }
        }
        Assert.True(store.Load().Entries is { Count: 7 } entries && entries.All(e => e.Title == "授权直播 #01") &&
            source.Fragments >= 12 && source.Flv == 3, "anonymous history and all seven playable recordings");
        var text = string.Join("\n", log.Since(0).Select(e => e.Line));
        foreach (var secret in new[] { Title, "自制音画", "山间日落", "模拟电台", "快手测试画面", "private-test-account", "source-demo", "demo-only", "fixture_hd", "jtvnw.net", AccountChecks.Dummy })
            Assert.True(!text.Contains(secret), "no private fields in logs");
        Assert.Passed("WebView2 Bilibili, Douyin, Kuaishou, TwitCasting and imported website, seven MKV decodes and private history");
    }
}
