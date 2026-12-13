using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using LiveDownloader.App;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Douyin;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static partial class DouyinChecks
{
    private static void CheckTextRecords()
    {
        static string Push(string text) => "<script>self.__pace_f.push([1," + JsonSerializer.Serialize(text) + "])</script>";
        string Record(string json, string key = "a2") =>
            Push("1:[]\n" + key + ":T" + Encoding.UTF8.GetByteCount(json).ToString("x") + ",") + Push(json);
        object Stream(string key = "$a2", int disable = 0) => new { live_core_sdk_data = new { pull_data = new
        {
            stream_data = key, options = new { qualities = new[] { new { sdk_key = "hd", resolution = "320x180",
                fps = 25, v_codec = 264, disable } } }
        } } };
        string page = Page(streams: Stream());
        string json = JsonSerializer.Serialize(new { data = new {
            hd = new { main = new { hls = Hls, flv = Flv } },
            other = new { main = new { hls = Hls.Replace("_hd.", "_other.") } }
        } });
        string valid = "{\"label\":\"自制🎵\"," + json[1..];
        StreamInfo Read(string body) => DouyinPage.Read(body, Number, true);
        var current = Read(page + Record(valid));
        var baseline = Read(Page());
        Assert.True(current.Formats?.Count == 2 && current.Formats.All(f =>
            baseline.Formats!.Any(f.Matches)) && current.Title == null && current.Preview?.Title == "自制音画",
            "UTF-8 byte length, explicit same-room SDK reference, only advertised tiers and same identities");
        Assert.True(Read(Record(valid) + page).Formats?.Count == 2, "reference record before room");
        foreach (var invalid in new[]
        {
            page, page + Record(valid, "b3"), page + Record(valid) + Record(valid),
            page + Push("a2:T1,") + Push(valid), page + Record("{invalid}"), Page(room: "999", streams: Stream()) + Record(valid),
            Page(streams: Stream(disable: 1)) + Record(valid), Page(paid: 1, streams: Stream()) + Record(valid),
            Page(login: true, streams: Stream()) + Record(valid),
            page + Record(json.Replace(Hls, "https://example.test/disallowed").Replace(Flv, "file:///local")),
            page + Record(json.Replace("\"main\":{", "\"main\":{\"is_encrypted\":true,")),
            page + Record(json.Replace("\"main\":{", "\"main\":{\"need_login\":true,"))
        })
            Assert.True(Read(invalid).Formats == null, "incomplete, unbound, disabled, restricted or ambiguous data rejected");
        string Pair(object first, object second) => JsonSerializer.Serialize(new
        {
            roomStore = new { roomInfo = new { web_rid = Number, room = new
                { status = 2, id_str = "456", stream_url = first }, web_stream_url = second } }
        });
        Assert.True(Read(Pair(new { stream_id = "incomplete" }, Maps())).Formats?.Count == 2,
            "metadata-only primary can use the same numbered room's full map");
        Assert.True(Read(Pair(new { stream_id = "incomplete", need_login = true }, Maps())).State ==
            ProbeState.LoginRequired && Read(Pair(new { stream_id = "incomplete" }, new { is_paid = true })) ==
            DouyinProbe.Restricted, "respect both maps' restrictions");
        Assert.Passed("Douyin explicit page text records, exact byte size, missing primary and restricted alternate");
    }

    private static async Task RefreshAsync(string root)
    {
        using var store = new AccountStore(Path.Combine(root, "刷新样例"), new WindowsAccountProtection());
        var account = store.Import(AccountImport.FromText(AccountText), false);
        int calls = 0;
        bool signed = false;
        Func<int, HttpResponseMessage> response = _ => PageReply(Page());
        var log = new SessionLog();
        using var client = new HttpClient(new Handler((request, _) =>
        {
            Assert.True(request.RequestUri == Input.Address && request.Headers.CacheControl?.NoCache == true &&
                request.Headers.Contains("Cookie") == signed, "same canonical room, no cache and no change of identity");
            return Task.FromResult(response(++calls));
        }));
        var probe = new YtDlpProbe("unused.exe") { Rooms = new DouyinProbe(client, TimeSpan.Zero) };
        async Task<StreamInfo> Fetch(Func<int, HttpResponseMessage> send, int expected)
        {
            calls = 0;
            response = send;
            var result = await probe.InspectAsync(signed ? Input.WithAccount(account) : Input, default, log.ForTask());
            Assert.Equal(expected, calls, "room read budget");
            return result;
        }

        foreach (bool useAccount in new[] { false, true })
        {
            signed = useAccount;
            var fresh = await Fetch(n => PageReply(n == 1 ? Page(streams: new { }) :
                Page().Replace("local-only", "fresh-address")), 2);
            Assert.True(fresh.State == ProbeState.Live && fresh.Formats!.All(f =>
                f.Sources!.Video.Address.Query.Contains("fresh-address")), "temporary DY-01 recovered with new URLs");
            var missing = await Fetch(_ => PageReply(Page(streams: new { })), 2);
            Assert.True(missing.Message.StartsWith("DY-01"), "still no data after one repeat");
            Assert.True((await Fetch(n => n == 1 ? new(HttpStatusCode.BadGateway) :
                PageReply(Page()), 2)).State == ProbeState.Live, "one transient 502");
            Assert.True((await Fetch(n => n == 1 ? throw new HttpRequestException(HttpRequestError.ConnectionError) :
                PageReply(Page()), 2)).State == ProbeState.Live, "one transient connection error");
            Assert.True((await Fetch(_ => Backoff(HttpStatusCode.ServiceUnavailable), 1)).Formats == null,
                "respect a room service's Retry-After");
            foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests })
                Assert.True((await Fetch(_ => new(status), 1)).Formats == null, "never retry denied access");
            foreach (string html in new[] { Page(login: true), Page(paid: 1), Page(status: 4), Page(status: 1),
                "<title>安全验证</title>", Page(streams: new { hls_pull_url = "https://invalid.example.test/" }),
                Page(streams: new { is_encrypted = true }) })
                Assert.True((await Fetch(_ => PageReply(html), 1)).Formats == null, "terminal room state");
        }

        var delayed = new YtDlpProbe("unused.exe") { Rooms = new DouyinProbe(client, TimeSpan.FromSeconds(10)) };
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        calls = 0;
        response = _ => { first.TrySetResult(); return PageReply(Page(streams: new { })); };
        using var cancellation = new CancellationTokenSource();
        var pending = delayed.InspectAsync(Input.WithAccount(account), cancellation.Token);
        await first.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await cancellation.CancelAsync();
        Assert.True((await pending.WaitAsync(TimeSpan.FromSeconds(2))).State == ProbeState.Cancelled && calls == 1,
            "cancel during retry delay");
        var lines = string.Join('\n', log.Snapshot().Lines.Concat(log.Since(0).Select(line => line.Line)));
        Assert.True(lines.Contains("1/1") && lines.Contains("DY-01") && !lines.Contains("fresh-address") &&
            !lines.Contains(Number) && !lines.Contains("LD_Demo") && !lines.Contains("https://"), "safe refresh messages");
        Assert.Passed("Douyin missing-data and transport retry once in each mode, access stops, cancellation and log privacy");
        await RefreshPlaylistAsync(Input.WithAccount(account));
        await RespectBackoffAsync(Input);
        await RespectBackoffAsync(Input.WithAccount(account));
        Assert.Passed("Douyin honors Retry-After on room, HLS playlist and data, and FLV without retries or URL renewal");
    }

    private static HttpResponseMessage Backoff(HttpStatusCode status)
    {
        var reply = new HttpResponseMessage(status);
        reply.Headers.RetryAfter = new(TimeSpan.FromMinutes(1));
        return reply;
    }

    private static async Task RespectBackoffAsync(LinkInput link)
    {
        var formats = DouyinPage.Read(Page(), Number, link.Account != null).Formats!;
        var hls = formats.Single(f => f.Container == "HLS").Sources!.Video;
        var flv = formats.Single(f => f.Container == "FLV").Sources!.Video;
        foreach (var (track, playlist, status) in new[]
        {
            (hls, true, HttpStatusCode.ServiceUnavailable),
            (hls, true, HttpStatusCode.Gone),
            (hls, false, HttpStatusCode.BadGateway),
            (flv, false, HttpStatusCode.ServiceUnavailable)
        })
        {
            int requests = 0, retries = 0;
            using var media = new HttpClient(new Handler((_, _) =>
            {
                requests++;
                return Task.FromResult(Backoff(status));
            }));
            var source = new MediaSource(link, retry: true, client: media);
            source.Retry.Changed = _ => retries++;
            try
            {
                if (playlist) await source.PlaylistAsync(track, default);
                else await source.CopyAsync(track, new(track.Address), Stream.Null, default);
                throw new InvalidOperationException("expected the media service to request a pause");
            }
            catch (RecordingException e)
            {
                Assert.True(!e.ExpiredPlaylist && e.Message.Contains("稍后") && requests == 1 && retries == 0,
                    $"Retry-After for HTTP {(int)status}, {requests} requests, {retries} retries");
            }
        }
    }

    private static async Task RefreshPlaylistAsync(LinkInput authorized)
    {
        var selected = DouyinPage.Read(Page(), Number, true).Formats!.Single(f => f.Container == "HLS");
        foreach (var (status, renewed, switched, success) in new[]
        {
            (HttpStatusCode.Gone, true, false, true),
            (HttpStatusCode.NotFound, true, false, true),
            (HttpStatusCode.Gone, false, false, false),
            (HttpStatusCode.NotFound, true, true, false),
            (HttpStatusCode.Forbidden, true, false, false),
            (HttpStatusCode.Unauthorized, true, false, false),
            (HttpStatusCode.TooManyRequests, true, false, false)
        })
        {
            int reads = 0, manifests = 0;
            var probe = new FakeProbe((link, _) =>
            {
                Assert.True(link == authorized, "no change of room or account");
                bool second = ++reads > 1;
                var page = Page(session: switched && second ? "999" : "456");
                if (renewed && second) page = page.Replace("local-only", "new-token");
                return Task.FromResult(DouyinPage.Read(page, Number, true));
            });
            using var media = new HttpClient(new Handler((request, _) =>
            {
                Assert.True(!request.Headers.Contains("Cookie") && request.RequestUri!.Query.Contains(
                    ++manifests == 1 ? "local-only" : "new-token"), "no credentials and never reload a known-expired URL");
                return Task.FromResult(manifests == 1 ? new HttpResponseMessage(status) :
                    PageReply("#EXTM3U\n#EXT-X-TARGETDURATION:1\n#EXTINF:1,\nfirst.ts\n"));
            }));
            try
            {
                var result = await new RecordingResolver(probe).ResolveAsync(authorized, selected,
                    new MediaSource(authorized, retry: true, client: media), default);
                Assert.True(success && result.Media.Video.Address.Query.Contains("new-token") && result.Video != null,
                    "fresh playlist for the exact chosen broadcast");
            }
            catch (RecordingException) { Assert.True(!success, "expected a playable fresh playlist"); }
            Assert.Equal(status is HttpStatusCode.Gone or HttpStatusCode.NotFound ? 2 : 1, reads, "bounded recheck");
            Assert.Equal(success ? 2 : 1, manifests, "retry only distinct URLs for 404/410, never for access restrictions");
        }
        Assert.Passed("Douyin before-start playlist renewal rejects stale URL, changed broadcast, denied and throttled media");
    }
}
