using System.Net;
using System.Net.Http;
using System.Text;
using LiveDownloader.App;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Douyin;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.AccountChecks;

namespace LiveDownloader.Tests;

internal static partial class DouyinChecks
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> serve)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var response = await serve(request, token);
            response.RequestMessage = request;
            return response;
        }
    }

    private static HttpResponseMessage PageReply(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private static HttpResponseMessage Redirect(string next) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(next) } };

    private static async Task RequestsAsync(string root)
    {
        using var store = new AccountStore(Path.Combine(root, "抖音账号"), new WindowsAccountProtection());
        var source = AccountImport.FromText(AccountText);
        Assert.True(source.Platform == "抖音" && source.Site == AccountSite.Douyin, "detect Douyin");
        var id = store.Import(source, true);
        store.Load();
        var current = store.Items.Single();
        Assert.True(current.Number == id.Number && current.Site == AccountSite.Douyin, "encrypted restart");
        var cookie = current.Read()!;
        foreach (var other in new[] { "https://www.douyin.com/", Room + "1", Flv, Hls,
            AlternateHls.Replace("http:", "https:"), AlternateFlv.Replace("http:", "https:"), "https://v.douyin.com/demo/" })
            Assert.True(cookie.ForRequest(Input.Address, new Uri(other)) == null, "never share account with other hosts or rooms");
        bool mixed = false;
        try { AccountImport.FromText(AccountText + SiteRow); }
        catch (InvalidDataException) { mixed = true; }
        Assert.True(mixed, "mixed account rejected");

        int calls = 0;
        bool expectAccount = false;
        Func<HttpRequestMessage, HttpResponseMessage> reply = _ => PageReply(Page());
        var log = new SessionLog();
        using var client = new HttpClient(new Handler((request, token) =>
        {
            calls++;
            token.ThrowIfCancellationRequested();
            Assert.True(request.Method == HttpMethod.Get && request.RequestUri?.Scheme == "https" &&
                request.RequestUri.Query.Length == 0 && request.RequestUri.Host is "live.douyin.com" or "v.douyin.com",
                "canonical request");
            bool attached = request.Headers.TryGetValues("Cookie", out var values);
            Assert.True(attached == expectAccount && (!attached || request.RequestUri == Input.Address &&
                values!.Single() == "LD_Demo=" + Dummy), "explicit room authorization");
            return Task.FromResult(reply(request));
        }));
        var probe = new YtDlpProbe("unused.exe") { Rooms = new DouyinProbe(client) };
        Task<StreamInfo> Fetch(LinkInput link) => probe.InspectAsync(link, default, log.ForTask(1));
        var shortLink = Link("https://v.douyin.com/Demo1/");
        Assert.Equal(ProbeState.NotLive, (await Fetch(Link("https://www.douyin.com/video/12"))).State,
            "short video classified separately");
        Assert.Equal(ProbeState.Invalid, (await Fetch(Link("https://live.douyin.com/"))).State, "home page");
        Assert.Equal(ProbeState.LoginRequired, (await Fetch(shortLink.WithAccount(current))).State, "no login on share link");
        Assert.Equal(0, calls, "invalid inputs never contacted");
        expectAccount = true;
        var secure = Input.WithAccount(current);
        var result = await Fetch(secure);
        Assert.True(result.State == ProbeState.Live && result.Title == null && result.Channel == null, "private room");
        reply = _ => Redirect("https://live.douyin.com/99");
        Assert.True(await Fetch(secure) == DouyinProbe.Restricted && calls == 2, "no redirect for a signed-in room");
        expectAccount = false;
        reply = message => message.RequestUri!.Host == "v.douyin.com" ? Redirect(Room + "?source=discard") : PageReply(Page());
        Assert.True((await Fetch(shortLink)).State == ProbeState.Live && calls == 4, "one public redirect into the same site");
        reply = _ => Redirect("https://external.test/");
        Assert.True(await Fetch(shortLink) == DouyinProbe.Short && calls == 5, "no external redirect");
        reply = _ => Redirect(shortLink.Key);
        Assert.True(await Fetch(shortLink) == DouyinProbe.Short && calls == 9, "bounded redirect loop");
        reply = _ => new(HttpStatusCode.TooManyRequests);
        Assert.True((await Fetch(Input)).Message.Contains("频率"), "rate-limited message");
        reply = _ => new(HttpStatusCode.Unauthorized);
        Assert.Equal(ProbeState.LoginRequired, (await Fetch(Input)).State, "login response");
        reply = _ => new(HttpStatusCode.Forbidden);
        Assert.True(await Fetch(Input) == DouyinProbe.Restricted, "denied response");
        reply = _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([]) { Headers = { ContentLength = 9000000 } } };
        Assert.True((await Fetch(Input)).Message.Contains("过大"), "size check before reading");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal(ProbeState.Cancelled, (await probe.InspectAsync(Input, cancelled.Token)).State, "canceled request");
        expectAccount = true;
        reply = _ => PageReply(Page(streams: new { hls_pull_url = "https://private.example.test/hidden" }));
        int before = calls;
        Assert.True((await Fetch(secure)).Message.StartsWith("DY-02") && calls == before + 1,
            "no implicit retry without the chosen account");
        reply = _ => { store.Remove(current); return PageReply(Page()); };
        Assert.Equal(ProbeState.LoginRequired, (await Fetch(secure)).State, "revoked during request");
        string lines = string.Join('\n', log.Snapshot().Lines.Concat(log.Since(0).Select(x => x.Line)));
        Assert.True(lines.Contains("DY-02"), "fixed reason in diagnostics");
        foreach (string secret in new[] { Dummy, Number, "local-only", "https://", "LD_Demo", current.Number, "private.example" })
            Assert.True(!lines.Contains(secret), "Douyin request privacy");
        Assert.Passed("Douyin login scope, site-only redirects, desktop and share requests, errors, cancellation and redaction");
    }

    private static async Task MediaAsync(string root, string tools, string parser)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "抖音模拟录制")).FullName;
        await using var signal = new RecordingOrigin(folder, tools) { Avc = true };
        await signal.PrepareAsync();
        using var store = new AccountStore(Path.Combine(folder, "accounts"), new WindowsAccountProtection());
        var selected = Input.WithAccount(store.Import(AccountImport.FromText(AccountText), false));
        int pages = 0;
        bool switched = false, escape = false;
        using var rooms = new HttpClient(new Handler((request, _) =>
        {
            Assert.True(request.RequestUri == Input.Address && request.Headers.Contains("Cookie"), "authorization on room only");
            pages++;
            string room = Page(session: switched ? "777" : "456");
            // Start with the original provider, refresh into the alternate playback nodes.
            if (pages > 1) room = room.Replace(Hls, AlternateHls).Replace(Flv, AlternateFlv);
            return Task.FromResult(PageReply(room));
        }));
        using var local = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false });
        int parts = 0, alternateHls = 0, alternateFlv = 0;
        using var media = new HttpClient(new Handler(async (request, token) =>
        {
            var address = request.RequestUri!;
            Assert.True(DouyinLink.MediaHost(address) && !request.Headers.Contains("Cookie") &&
                request.Headers.Referrer?.AbsoluteUri == DouyinLink.Origin + "/", "media request is isolated");
            if (escape) return Redirect("https://other.douyinliving.com/segment");
            if (address.IdnHost == "pull-hls-node1.douyinliving.com") Interlocked.Increment(ref alternateHls);
            if (address.IdnHost == "pull-flv-node1.douyinliving.com") Interlocked.Increment(ref alternateFlv);
            string path = address.AbsolutePath switch
            {
                "/live/fixture_hd.m3u8" => "/media.m3u8",
                "/live/fixture_hd.flv" => "/test.flv",
                _ => "/" + Path.GetFileName(address.AbsolutePath)
            };
            Interlocked.Increment(ref parts);
            // Fixture transport only. There are no outgoing network calls to a live platform or CDN.
            return await local.GetAsync(new Uri(signal.Input.Address, path), HttpCompletionOption.ResponseHeadersRead, token);
        }));
        var probe = new YtDlpProbe(parser) { Rooms = new DouyinProbe(rooms) };
        var recorder = new Recorder(probe, tools) { MediaClient = media };
        var log = new SessionLog();
        var info = await probe.InspectAsync(selected, default, log.ForTask());
        var hls = info.Formats!.Single(f => f.Container == "HLS");
        var flv = info.Formats!.Single(f => f.Container == "FLV");
        switched = true;
        var wrong = await recorder.CheckAsync(selected, hls, default);
        Assert.True(!wrong.CanStart && parts == 0, "changed broadcast not contacted");
        switched = false;
        escape = true;
        var denied = await recorder.CheckAsync(selected, hls, default);
        Assert.True(!denied.CanStart && denied.Explanation.Contains("范围"), "off-site media redirect blocked");
        escape = false;
        foreach (var variant in new[] { hls, flv })
        {
            signal.Requests.Clear();
            var options = await recorder.CheckAsync(selected, variant, default);
            Assert.True(options.CanStart, options.Explanation);
            var request = new RecordingRequest(selected, "模拟直播", variant, folder, RecordingContainer.Mkv,
                StartPoint.Current, TimeSpan.FromSeconds(3)) { Log = log.ForTask() };
            var result = await recorder.RecordAsync(request, new Progress<RecordingProgress>(), default)
                .WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(result.Playable && result.Duration.TotalSeconds is > 2.5 and < 3.6,
                $"{variant.Container}: {result.Message}, {result.Duration}");
            await signal.DecodeAsync(result.FilePath!);
        }
        Assert.True(alternateHls > 1 && alternateFlv > 0, "alternate nodes reached only through the fixture transport");
        Assert.True(pages >= 7 && parts > 5, "preflight, startup and fragments exercised");
        string logs = string.Join('\n', log.Snapshot().Lines.Concat(log.Since(0).Select(x => x.Line)));
        foreach (string privateText in new[] { Dummy, "LD_Demo", Number, "local-only", ".douyincdn.com", ".douyinliving.com", ".douyin.com" })
            Assert.True(!logs.Contains(privateText), "no account, tracking or media data in diagnostics");
        Assert.Passed("Douyin room checks, fresh URLs, denied CDN redirect, isolated real HLS and FLV to timed MKV with full decode");
    }
}
