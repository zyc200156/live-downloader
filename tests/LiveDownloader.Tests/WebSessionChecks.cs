using System.Text;
using System.Text.Json;
using LiveDownloader.App;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.Tests;

internal static partial class WebSessionChecks
{
    private const string Room = "https://live.bilibili.com/12345";
    private const string Douyin = "https://live.douyin.com/123456789012";
    private const string Title = "傍晚的测试直播";

    private static LinkInput Link(string text) =>
        LinkInput.TryCreate(text, out var input) ? input : throw new InvalidOperationException();

    private static string BiliPage()
    {
        object Source(bool hls) => new
        {
            protocol_name = hls ? "http_hls" : "http_stream",
            format = new[] { new
            {
                format_name = hls ? "fmp4" : "flv",
                codec = new[] { new
                {
                    codec_name = "avc", drm = false, current_qn = 250, accept_qn = new[] { 10000, 250 },
                    media_info = new { height = 180, width = 320 }, audio_codecs = new { @base = "mp4a.40.2" },
                    base_url = hls ? "/source.m3u8?" : "/ultra_high_res.flv?",
                    url_info = new[] { new { host = "https://edge.bilivideo.com", extra = "session=demo-only" },
                        new { host = "https://mirror.bilivideo.com", extra = "session=demo-only" } }
                } }
            } }
        };
        var data = new
        {
            roomInfoRes = new { code = 0, data = new
            {
                room_info = new { room_id = 12345, short_id = 123, live_start_time = 100, live_status = 1,
                    lock_status = 0, hidden_status = 0, title = Title, cover = "https://i1.hdslb.com/bfs/live/fixture.jpg" },
                anchor_info = new { base_info = new { uname = "模拟主播" } }
            } },
            roomInitRes = new { code = 0, data = new
            {
                room_id = 12345, live_status = 1, live_time = 100, is_locked = false, is_hidden = false, encrypted = false,
                playurl_info = new { playurl = new { stream = new[] { Source(true), Source(false) } } }
            } }
        };
        return "<html><script>window.__NEPTUNE_IS_MY_WAIFU__ = " + JsonSerializer.Serialize(data) + ";</script></html>";
    }

    private static string BiliPlayer()
    {
        using var doc = BilibiliRoomPage.Parse(Encoding.UTF8.GetBytes(BiliPage()))!;
        return doc.RootElement.GetProperty("roomInitRes").GetRawText()
            .Replace("\"current_qn\":250", "\"current_qn\":10000")
            .Replace("demo-only", "source-demo");
    }

    private sealed class Browser(AccountSite site, string html) : IWebRoomSession
    {
        public AccountSite Site => site;
        public WebSignIn SignIn { get; init; } = WebSignIn.Confirmed;
        public bool Closed { get; private set; }
        public int Status = 200;
        public int Calls;
        public byte[]? Buffer;
        public Action? BeforeReturn;
        public Task<WebRoomPage> OpenAsync(Uri address, CancellationToken token)
        {
            Calls++;
            Assert.True(address.AbsoluteUri == (site == AccountSite.Bilibili ? Room : Douyin),
                "only the numbered room, no tracking or credentials");
            Buffer = Encoding.UTF8.GetBytes(html);
            BeforeReturn?.Invoke();
            return Task.FromResult(new WebRoomPage(Status, Buffer));
        }
        public void Dispose() => Closed = true;
    }

    internal static async Task RunAsync(string root, string? snapshots, string? tools)
    {
        string folder = Path.Combine(root, "web-profile");
        using var accounts = new AccountStore(folder, new WindowsAccountProtection());
        var browser = new Browser(AccountSite.Bilibili, BiliPage());
        var selected = accounts.OpenWeb(browser);
        var input = Link(Room + "?tracking=discard#demo").WithAccount(selected);
        var probe = new YtDlpProbe("must-not-run.exe");
        var info = await probe.InspectCardAsync(input, default, default);
        Assert.True(info.State == ProbeState.Live && info.Formats is { Count: 2 } &&
            info.Preview is { Title: Title, Channel: "模拟主播", Covers.Count: 1 } &&
            info.Title == null && info.Thumbnail == null && info.Channel == null &&
            info.Formats.All(f => f.Quality == "超清" && f.Width == 320 && f.Height == 180 &&
                f.Sources!.Video.Address.Query == "?session=demo-only") && !info.ToString().Contains(Title) &&
            !JsonSerializer.Serialize(info).Contains("demo-only") && browser.Calls == 1 && browser.Buffer!.All(b => b == 0),
            "only delivered streams, no public fallback or persisted room page");
        Assert.True(!selected.Remembered && selected.IsWeb && selected.Expires == null &&
            selected.Read()!.ForRequest(input.Address, input.Address) == null, "browser never hands out credentials");
        try { using var transfer = AccountTransfer.Begin(selected); throw new Exception("unexpected browser transfer"); }
        catch (InvalidOperationException) { }
        Assert.True(!Directory.Exists(folder), "no export to file or parser");
        foreach (var bad in new[] { Douyin, "https://www.bilibili.com/12345", Room + "/post", "http://live.bilibili.com/12345" })
            Assert.Equal(ProbeState.LoginRequired, (await probe.InspectAsync(Link(bad).WithAccount(selected), default)).State,
                "wrong room scope");
        browser.Status = 403;
        Assert.True((await probe.InspectAsync(input, default)).State == ProbeState.LoginRequired && browser.Calls == 2,
            "no retry or public fallback on 403");
        var current = accounts.OpenWeb(new Browser(AccountSite.Bilibili, BiliPage()), selected);
        Assert.True(browser.Closed && selected.Revoked && current.Available, "replace browser");
        current.LastUse -= AccountStore.IdleMinutes * 60_000L + 3;
        Assert.True(accounts.SignOutIdle(_ => true) == 0 && current.Available, "active sessions stay alive");
        current.LastUse -= AccountStore.IdleMinutes * 60_000L + 3;
        Assert.True(accounts.SignOutIdle(_ => false) == 1 && current.Revoked, "idle session disposed");
        var dy = new Browser(AccountSite.Douyin, DouyinChecks.Page());
        var dyAccount = accounts.OpenWeb(dy);
        var dyInput = Link(Douyin).WithAccount(dyAccount);
        var result = await probe.InspectAsync(dyInput, default);
        Assert.True(result.State == ProbeState.Live && result.Preview?.Title == "自制音画" &&
            result.Title == null && result.Formats?.Count == 2 && dy.Calls == 1, "Douyin first-party room");
        dy.BeforeReturn = () => accounts.Remove(dyAccount);
        Assert.True((await probe.InspectAsync(dyInput, default)).State == ProbeState.LoginRequired && dy.Closed,
            "dropping an account during navigation invalidates a late response");
        Assert.Passed("web session routes, matching rooms, protected identity, no export, no fallback, replacement and idle expiry");
        ValidateBili(info);
        await BrowserAsync(root, snapshots, tools);
    }

    private static void ValidateBili(StreamInfo original)
    {
        string page = BiliPage();
        StreamInfo Read(string body) => BilibiliWebRoom.Read(Encoding.UTF8.GetBytes(body), new(Room));
        foreach (string field in new[] { "is_hidden", "is_locked", "encrypted", "drm" })
            Assert.True(Read(page.Replace($"\"{field}\":false", $"\"{field}\":true")).Formats == null, "restricted " + field);
        foreach (string body in new[] { "", page.Replace("12345", "12346"), page.Replace("bilivideo.com", "example.org"),
            page.Replace("https://", "http://"), page.Replace("\"live_time\":100", "\"live_time\":125"),
            page.Replace("\"drm\":false", "\"drm\":false,\"drm_key_systems\":[\"active\"]") })
            Assert.True(Read(body).Formats == null && Read(body).Preview == null, "reject mismatched or protected pages");
        Assert.True(Read(page.Replace("\"live_status\":1", "\"live_status\":0")).State == ProbeState.Upcoming,
            "offline status");
        var bytes = Encoding.UTF8.GetBytes(page);
        Uri room = new(Room);
        var endpoint = BilibiliWebRoom.Player(room, bytes);
        Assert.True(endpoint?.Host == "api.live.bilibili.com" && endpoint.Query.Contains("room_id=12345&") &&
            BilibiliWebRoom.Player(new("https://live.bilibili.com/123"), bytes) == endpoint &&
            BilibiliWebRoom.Player(new("https://live.bilibili.com/111"), bytes) == null &&
            BilibiliWebRoom.Player(room, Encoding.UTF8.GetBytes(page.Replace("\"is_locked\":false", "\"is_locked\":true"))) == null,
            "a matching open room is required before requesting player data");
        string player = BiliPlayer();
        foreach (var invalid in new[] { player.Replace("\"room_id\":12345", "\"room_id\":12346"),
            player.Replace("\"live_time\":100", "\"live_time\":101"), player.Replace("\"live_status\":1", "\"live_status\":2"),
            player.Replace("\"drm\":false", "\"drm\":true"), player.Replace("\"encrypted\":false", "\"encrypted\":true"),
            player.Replace("bilivideo.com", "invalid.example"), """{"code":-101}""", """{"code":0,"data":{}}""", "" })
        {
            var no = BilibiliWebRoom.Read(bytes, room, Encoding.UTF8.GetBytes(invalid));
            Assert.True(no.Formats == null && no.Preview == null, "the initial room cannot override a failed player response");
        }
        var result = BilibiliWebRoom.Read(bytes, room, Encoding.UTF8.GetBytes(player));
        Assert.True(result.Formats is { Count: 4 } && result.Formats[0].Quality == "原画" &&
            result.Formats[0].Sources!.Video.Address.Query == "?session=source-demo" &&
            BilibiliWebRoom.Read(bytes, room, Encoding.UTF8.GetBytes(player.Replace("\"current_qn\":10000",
                "\"current_qn\":250"))).Formats is { Count: 2 }, "only delivered qualities, same broadcast and merged mirrors");
        Assert.Passed("Bilibili player rejects stale rooms, missing playback, protected streams and false quality labels");
        var refreshed = Read(page.Replace("demo-only", "new-address"));
        var changed = Read(page.Replace(":100,", ":125,"));
        Assert.True(original.Formats!.First().Matches(refreshed.Formats!.First()) &&
            !original.Formats!.First().Matches(changed.Formats!.First()), "refresh stays in the same live session");
        foreach (string address in new[] { "http://passport.bilibili.com/login", "https://passport.bilibili.com.x.org/",
            "https://x@passport.bilibili.com/", "https://passport.bilibili.com:8443/", "file:///C:/index.html",
            "https://live.douyin.com/" })
            Assert.True(!WebLoginWindow.LoginOrigin(AccountSite.Bilibili, address), "blocked login origin");
        foreach (string address in new[] { Douyin, Room + "?marker=bad", Room + "#other", Room + "/other",
            "https://live.bilibili.com/012345", "https://live.bilibili.com:444/12345" })
            Assert.True(!WebLoginWindow.IsRoom(AccountSite.Bilibili, new(address)), "blocked room origin");
        Assert.Passed("web login origins, Bilibili room status, no DRM, quality scope, CDN boundaries and live start time");
    }
}
