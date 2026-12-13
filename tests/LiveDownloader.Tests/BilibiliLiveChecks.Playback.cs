using System.Net;
using System.Net.Http;
using LiveDownloader.Core;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static partial class BilibiliLiveChecks
{
    private static void CheckMedia(HttpRequestMessage request)
    {
        Assert.True(request.Headers.Referrer?.AbsoluteUri == Room &&
            request.Headers.UserAgent.ToString() == Agent && !request.Headers.Contains("Origin") &&
            !request.Headers.Contains("Cookie") && request.Headers.Authorization == null &&
            !request.Headers.ToString().Contains("local-only"), "same bounded media headers, no cross-domain credentials");
    }

    private static async Task TestRequestsAsync(LinkInput selected, LinkInput plain, StreamInfo info)
    {
        var log = new SessionLog();
        var hls = info.Formats!.First(f => f.Container == "HLS").Sources!.Video;
        var flv = info.Formats!.First(f => f.Container == "FLV").Sources!.Video;
        int calls = 0;
        var status = HttpStatusCode.Forbidden;
        using var client = new HttpClient(new Handler((request, _) =>
        {
            calls++;
            CheckMedia(request);
            return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request });
        }));
        foreach (var input in new[] { selected, plain })
        {
            var source = new MediaSource(input, log.ForTask(), true, client);
            foreach (string stage in new[] { "HLS 清单", "HLS 分片", "FLV 媒体" })
            {
                status = stage == "HLS 分片" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
                int before = calls;
                try
                {
                    if (stage == "HLS 清单") await source.PlaylistAsync(hls, default);
                    else
                    {
                        var track = stage == "HLS 分片" ? hls : flv;
                        await source.CopyAsync(track, new(track.Address), Stream.Null, default);
                    }
                    throw new InvalidOperationException("access denied but request accepted");
                }
                catch (RecordingException e)
                {
                    Assert.True(calls == before + 1 && e.Message.Contains(stage) &&
                        e.Message.Contains(input.Account == null ? "公开" : "授权") && e.Message.Contains($"HTTP {(int)status}"),
                        "access denial reports the stage without retries or anonymous fallback");
                }
            }
        }

        foreach (string target in new[] { "https://media.bilivideo.cn/test", "https://media.bilivideo.com.example.test/test",
            "https://notbilivideo.com/test", "https://media.bilivideo.com:8443/test" })
        {
            int count = 0;
            using var redirects = new HttpClient(new Handler((request, _) =>
            {
                if (++count == 1)
                {
                    CheckMedia(request);
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
                        { Headers = { Location = new Uri(target) } });
                }
                Assert.True(request.RequestUri?.AbsoluteUri == target && !request.Headers.Contains("Cookie") &&
                    request.Headers.Authorization == null && (request.Headers.Referrer != null) == target.Contains(".cn/"),
                    "query-free room only to recognized media destinations on redirect");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) });
            }));
            await new MediaSource(selected, client: redirects).CopyAsync(flv, new(flv.Address), Stream.Null, default);
            Assert.Equal(2, count, "single redirect");
        }
        var logs = string.Join('\n', log.Snapshot().Lines);
        Assert.True(!logs.Contains("12345") && !logs.Contains("bilivideo") && !logs.Contains(AccountChecks.Dummy) &&
            !logs.Contains(Author) && !logs.Contains(Title), "sanitized denial logs");
        Assert.Passed("BiliLive media scope on redirects, exact 401/403 stage, no account fallback and safe diagnostics");
    }

    private static async Task PlaybackAsync(string folder, string tools, LinkInput selected, StreamInfo info, string? snapshots)
    {
        await using var signal = new RecordingOrigin(folder, tools) { Fragmented = true };
        await signal.PrepareAsync();
        await signal.PrepareFragmentedAvcAsync();
        using var local = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false });
        int manifests = 0, init = 0, video = 0, flv = 0, probes = 0;
        using var media = new HttpClient(new Handler(async (request, token) =>
        {
            CheckMedia(request);
            string name = Path.GetFileName(request.RequestUri!.AbsolutePath);
            if (name == "source.m3u8") { manifests++; name = "media.m3u8"; }
            else if (name == "ultra_high_res.flv") { flv++; name = "test.flv"; }
            else if (name == "init.mp4") init++;
            else if (name.EndsWith(".m4s")) video++;
            else throw new InvalidOperationException("unexpected media selection");
            var response = await local.GetAsync(new Uri(signal.Input.Address, "/" + name), token);
            // Keep subsequent relative segment requests in this simulated transport.
            response.RequestMessage = request;
            return response;
        }));
        var probe = new FakeProbe((input, _) =>
        {
            Assert.True(input.Account == selected.Account, "same selection for preflight and actual start");
            probes++;
            return Task.FromResult(ProbeReader.Read(Listing(), "", 0, input));
        });
        var service = new Recorder(probe, tools) { MediaClient = media };
        var store = new HistoryStore(Path.Combine(folder, "history"));
        var log = new SessionLog();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        foreach (var (tier, type) in new[] { ("原画", "HLS"), ("超清", "FLV") })
        {
            var choice = info.Formats!.Single(f => f.Quality == tier && f.Container == type);
            var options = await service.CheckAsync(selected, choice, deadline.Token);
            Assert.True(options.CanStart, options.Explanation);
            var request = new RecordingRequest(selected, "授权直播 #01", choice, folder, RecordingContainer.Mkv,
                StartPoint.Current, TimeSpan.FromSeconds(3)) { Log = log.ForTask() };
            var (recording, saved) = await store.RecordAsync(service, request, new Progress<RecordingProgress>(), deadline.Token);
            Assert.True(saved && recording.Playable && recording.Duration.TotalSeconds is > 2.5 and < 3.6 &&
                recording.Quality.Contains(tier), type + " " + recording.Message);
            await signal.DecodeAsync(recording.FilePath!);
        }
        Assert.True(probes == 4 && manifests >= 2 && init > 0 && video >= 3 && flv == 1,
            "preflight, initial playlist, init data, multiple fragments and FLV");
        var history = store.Load();
        Assert.True(history.Entries.Count == 2 && history.Entries.All(e => e.Title == "授权直播 #01" &&
            !e.FilePath!.Contains(Title)), "no room title in saved recordings");
        Assert.Passed("BiliLive simulated source fMP4 HLS and ultra-high FLV to real MKV, anonymous history and full decode");
        signal.Requests.Clear();
        await NamingAsync(folder, tools, info, media, signal, snapshots);
    }
}
