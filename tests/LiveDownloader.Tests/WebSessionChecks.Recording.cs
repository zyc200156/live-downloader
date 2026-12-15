using System.Net;
using System.Net.Http;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static partial class WebSessionChecks
{
    private sealed class Refused(string agent) : HttpMessageHandler
    {
        public HttpStatusCode Status;
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Assert.True(request.Headers.UserAgent.ToString() == agent && request.Headers.Referrer?.AbsoluteUri == Room &&
                !request.Headers.Contains("Cookie") && !request.Headers.Contains("Origin") && request.Headers.Authorization == null &&
                request.RequestUri?.Host == "edge.bilivideo.com" && request.RequestUri.Query == "?session=source-demo",
                "the selected player supplied the exact track and runtime, without browser credentials");
            var result = new HttpResponseMessage(Status) { RequestMessage = request };
            if (Status == HttpStatusCode.Redirect)
                result.Headers.Location = new Uri("https://edge.bilivideo.com.example.org/media.flv");
            return Task.FromResult(result);
        }
    }

    private static async Task CheckBiliDenialAsync(LinkInput input, StreamInfo info, string browserAgent)
    {
        var hls = info.Formats!.First(f => f.Container == "HLS" && f.Quality == "原画").Sources!.Video;
        var flv = info.Formats!.First(f => f.Container == "FLV" && f.Quality == "原画").Sources!.Video;
        var part = new Uri(hls.Address, "segment.m4s?session=source-demo");
        using var denied = new Refused(browserAgent);
        using var client = new HttpClient(denied);
        var log = new SessionLog();
        var source = new MediaSource(input, log.ForTask(), true, client);
        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.Redirect })
        foreach (var stage in new[] { "HLS 清单", "HLS 分片", "FLV 媒体" })
        {
            denied.Status = status;
            int requests = denied.Requests;
            try
            {
                if (stage == "HLS 清单") await source.PlaylistAsync(hls, default);
                else if (stage == "HLS 分片") await source.CopyAsync(hls, new(part), Stream.Null, default);
                else await source.CopyAsync(flv, new(flv.Address), Stream.Null, default);
                throw new InvalidOperationException("unexpected access");
            }
            catch (RecordingException ex)
            {
                Assert.True(denied.Requests == requests + 1 && input.Account!.Available &&
                    (status == HttpStatusCode.Redirect ? ex.Message.Contains("超出当前站点") :
                     status == HttpStatusCode.TooManyRequests ? ex.Message.Contains("频率") && ex.Message.Contains("429") :
                        ex.Message.Contains("网页登录") && ex.Message.Contains(stage) && ex.Message.Contains($"HTTP {(int)status}")) &&
                    !ex.Message.Contains("source-demo") && !ex.Message.Contains("bilivideo"), "one request, specific safe failure");
            }
        }
        var text = string.Join('\n', log.Snapshot().Lines);
        Assert.True(!text.Contains(Title) && !text.Contains("source-demo") && !text.Contains("bilivideo") &&
            !text.Contains("12345") && !text.Contains(browserAgent), "no request details in diagnostics");
        Assert.Passed("Web Bilibili HLS playlist, segment and FLV reject 401, 403, 429 and foreign redirects without a retry");
    }

    private sealed class Media(RecordingOrigin signal, HttpClient client, string browserAgent) : HttpMessageHandler
    {
        public int Fragments;
        public int Flv;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.True(!request.Headers.Contains("Cookie") && request.Headers.Authorization == null &&
                !request.Headers.ToString().Contains("demo-only") && !request.Headers.ToString().Contains(AccountChecks.Dummy),
                "no account data on any media request");
            if (request.RequestUri!.Host.EndsWith(".bilivideo.com", StringComparison.Ordinal))
                Assert.True(request.Headers.Referrer?.AbsoluteUri == Room &&
                    request.Headers.UserAgent.ToString() == browserAgent && !request.Headers.Contains("Origin"),
                    "same runtime and clean room on web HLS manifests, parts and FLV");
            else if (request.RequestUri.Host is "cdn.flv.huya.com" or "cdn.douyucdn.cn")
                Assert.True(request.Headers.UserAgent.ToString() == browserAgent &&
                    request.Headers.Referrer?.AbsoluteUri == (request.RequestUri.Host == "cdn.flv.huya.com"
                        ? "https://www.huya.com/" : "https://www.douyu.com/"), "channel origin only");
            else
                Assert.True(request.Headers.UserAgent.ToString() != browserAgent,
                    "do not send a runtime identifier with unrelated media");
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
        LinkInput dy, LinkInput ks, LinkInput tc, LinkInput hy, LinkInput douyu, AccountStore accounts, string browserAgent)
    {
        await using var signal = new RecordingOrigin(folder, tools) { Fragmented = true };
        await signal.PrepareAsync();
        await signal.PrepareFragmentedAvcAsync();
        using var loopback = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false });
        using var source = new Media(signal, loopback, browserAgent);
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
        foreach (var input in new[] { bili, dy, ks, tc, hy, douyu, another })
        {
            var probe = input == another ? fallback : browser;
            var recorder = new Recorder(probe, tools) { MediaClient = transport };
            var info = await probe.InspectAsync(input, limit.Token);
            Assert.True(info.Preview?.Title != null && info.Title == null && info.Formats?.Count >= (input == hy || input == douyu ? 1 : 2), "active room preview");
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
        Assert.True(store.Load().Entries is { Count: 9 } entries && entries.All(e => e.Title == "授权直播 #01") &&
            source.Fragments >= 12 && source.Flv == 5, "anonymous history and all nine playable recordings");
        var text = string.Join("\n", log.Since(0).Select(e => e.Line));
        foreach (var secret in new[] { Title, "自制音画", "山间日落", "模拟电台", "模拟虎牙直播", "模拟斗鱼直播", "快手测试画面", "private-test-account", "source-demo", "demo-only", "fixture_hd", "jtvnw.net", AccountChecks.Dummy })
            Assert.True(!text.Contains(secret), "no private fields in logs");
        Assert.Passed("WebView2 six sites and imported website, nine MKV decodes and private history");
    }
}
