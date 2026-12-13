using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media;
using LiveDownloader.App;
using LiveDownloader.App.Controls;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static partial class BilibiliLiveChecks
{
    private const string Room = "https://live.bilibili.com/12345";
    private const string Link = Room + "?tracking=local-only#fragment";
    private const string Author = "星野工作室";
    private const string Title = "湖畔日落 · 现场音乐";
    private const string Cover = "https://i0.hdslb.com/bfs/live/new_room_cover/demo.jpg";
    private const string Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36";
    private const string Authorization = AccountChecks.FileHeader +
        ".bilibili.com\tTRUE\t/\tTRUE\t0\tLD_DEMO\t" + AccountChecks.Dummy + "\n";

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> serve)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token) =>
            serve(message, token);
    }

    // Two mirrors per container, no resolution or audio codec, as in the issue #8 comparison.
    private static string Listing(bool original = true, string agent = Agent)
    {
        var formats = new List<object>();
        foreach (var (tier, name, rank) in new[] { ("ultra_high_res", "超清", 2), ("source", "原画", 4) })
        {
            if (!original && tier == "source") continue;
            for (int i = 0; i < 4; i++)
            {
                bool hls = i < 2;
                formats.Add(new
                {
                    format_id = $"{tier}-{i}", format_note = name, quality = rank,
                    ext = hls ? "fmp4" : "flv", protocol = hls ? "m3u8" : "https",
                    vcodec = "avc", url = $"https://demo{i}.bilivideo.com/{tier}." + (hls ? "m3u8" : "flv") + "?test=only"
                });
            }
        }
        return JsonSerializer.Serialize(new
        {
            id = "12345", extractor_key = "BiliLive", is_live = true, title = Title, thumbnail = Cover, formats,
            http_headers = new Dictionary<string, string>
            {
                ["User-Agent"] = agent, ["Referer"] = "https://other.example.test/private?tracking=local-only",
                ["Origin"] = "https://example.test", ["Cookie"] = AccountChecks.Dummy, ["Authorization"] = "ignored"
            }
        });
    }

    private static string Page(int id = 12345, int hidden = 0, int locked = 0, int live = 1, int code = 0) =>
        "<script>window.__NEPTUNE_IS_MY_WAIFU__=" + JsonSerializer.Serialize(new
        {
            roomInfoRes = new { code, data = new
            {
                room_info = new { room_id = 45678, short_id = id, live_status = live,
                    lock_status = locked, hidden_status = hidden, title = "备用标题", cover = Cover },
                anchor_info = new { base_info = new { uname = Author } }
            }}
        }) + ";</script>";

    public static async Task RunAsync(string root, string? tools, string? snapshots)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "哔哩哔哩自制样例")).FullName;
        using var store = new AccountStore(Path.Combine(folder, "accounts"), new WindowsAccountProtection());
        var account = store.Import(AccountImport.FromText(Authorization), false);
        if (!LinkInput.TryCreate(Link, out var plain)) throw new InvalidOperationException();
        var selected = plain.WithAccount(account);
        var json = Listing();
        var signed = ProbeReader.Read(json, "", 0, selected);
        var anonymous = ProbeReader.Read(Listing(false), "", 0, plain);
        Assert.True(anonymous.Formats is { Count: 2 } && anonymous.Formats.All(f => f.Quality == "超清"),
            "public response has only the two available formats");
        var mirrors = Enumerable.Range(0, 8).Select(i => new
        {
            format_id = $"ultra_high_res-{i}", format_note = "超清",
            ext = i % 4 < 2 ? "flv" : "fmp4", protocol = i % 4 < 2 ? "https" : "m3u8",
            vcodec = i is < 2 or >= 6 ? "hevc" : "avc", url = $"https://demo{i}.bilivideo.com/test"
        });
        var mixed = JsonSerializer.Serialize(new { id = "12345", extractor_key = "BiliLive", is_live = true,
            formats = mirrors });
        var codecs = ProbeReader.Read(mixed, "", 0, selected).Formats!;
        Assert.True(codecs.Count == 4 && codecs.Select(f => (f.Container, f.Codec)).ToHashSet().SetEquals(
            [("FLV", "H.264"), ("FLV", "H.265"), ("HLS", "H.264"), ("HLS", "H.265")]),
            "BiliLive 0.9.0 field report: distinct AVC and HEVC on both transports");
        var choices = signed.Formats!;
        Assert.True(choices.Count == 4 && choices.First().Quality == "原画" &&
            choices.Select(f => (f.Quality, f.Container)).ToHashSet().SetEquals(
                [("原画", "HLS"), ("原画", "FLV"), ("超清", "HLS"), ("超清", "FLV")]),
            "signed response retains two qualities, HLS and FLV, deduplicates only mirrors");
        Assert.True(choices.All(f => f.Sources!.Video.UserAgent == Agent && f.Label.StartsWith(f.Quality) &&
            f.Sources.Video.BilibiliPage?.AbsoluteUri == Room && f.Sources.Video.Origin == null),
            "fixed quality names and trusted page without imported headers");
        Assert.True(signed.Preview is { Title: Title, Channel: null, Covers.Count: 1 } &&
            signed.Title == null && signed.Channel == null && signed.Thumbnail == null &&
            !signed.ToString().Contains(Title) && !JsonSerializer.Serialize(signed).Contains("hdslb"),
            "authorized room appears only in task preview");
        foreach (string untrusted in new[] { json.Replace("BiliLive", "Generic"), json.Replace("12345", "54321") })
        {
            var other = ProbeReader.Read(untrusted, "", 0, selected);
            Assert.True(other.Preview == null && other.Formats!.All(f => f.Quality == "" &&
                f.Sources!.Video.BilibiliPage == null && f.Sources.Video.UserAgent == null),
                "unrelated extractor or room must not get the display or request policy");
        }
        Assert.True(ProbeReader.Read(Listing(agent: AccountChecks.Dummy), "", 0, selected).Formats!
            .All(f => f.Sources!.Video.UserAgent == null), "ignore untrusted agent text");
        Assert.True(ProbeReader.Read(json.Replace("\"is_live\":true", "\"is_live\":true,\"availability\":\"needs_auth\""),
            "", 0, selected).State == ProbeState.LoginRequired, "login restriction respected");
        foreach (string bad in new[] { "https://live.bilibili.com/0", Room + "/private", Room.Replace("https", "http"),
            Room.Replace(".com/", ".com.example.test/"), Room.Replace(".com/", ".com:8443/") })
            Assert.True(BilibiliLive.Number(new Uri(bad)) == null, "limit numeric room input");
        Assert.Equal("12345", BilibiliLive.Number(new Uri(Room.Replace("/12345", "/blanc/12345/"))), "desktop room");
        foreach (string bad in new[] { Cover + "?track=private", Cover.Replace("i0.", "cdn."), Cover.Replace("https", "http"),
            Cover.Replace(".com/", ".com.example.test/"), Cover.Replace("/live/", "/other/"), Cover + "#local" })
            Assert.True(BilibiliLive.Cover(bad) == null, "only public site cover paths");
        Assert.Passed("BiliLive anonymous four-row and authorized eight-row listings, safe image hosts and metadata separation");

        int pages = 0;
        string body = Page();
        using var pagesClient = new HttpClient(new Handler((request, _) =>
        {
            pages++;
            Assert.True(request.RequestUri?.AbsoluteUri == Room && !request.Headers.Contains("Cookie") &&
                request.Headers.Authorization == null && request.Headers.Referrer == null, "only numeric public room page");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/html")
            });
        }));
        var filled = await BilibiliRoomPage.CompleteAsync(selected, signed, default, pagesClient);
        var publicDetails = await BilibiliRoomPage.CompleteAsync(plain, anonymous, default, pagesClient);
        Assert.True(filled.Preview is { Title: Title, Channel: Author } && publicDetails.Preview?.Channel == Author &&
            filled.Formats == signed.Formats && filled.Channel == null, "room ID and anchor, display only");
        await BilibiliRoomPage.CompleteAsync(selected, filled, default, pagesClient);
        Assert.Equal(2, pages, "no redundant page requests");
        foreach (string invalid in new[] { Page(id: 777), Page(hidden: 1), Page(locked: 1), Page(live: 0),
            Page(code: -1), "<html>unavailable</html>", Page().Replace("roomInfoRes", "broken\"") })
        {
            body = invalid;
            Assert.True(await BilibiliRoomPage.CompleteAsync(selected, signed, default, pagesClient) == signed,
                "no data from hidden, offline, mismatched or malformed room");
        }
        body = Page();
        var missing = signed with { Preview = new RoomPreview(null, null, []) };
        var complete = await BilibiliRoomPage.CompleteAsync(selected, missing, default, pagesClient);
        Assert.True(complete.Preview is { Title: "备用标题", Channel: Author, Covers.Count: 1 } &&
            complete.Title == null && complete.Thumbnail == null, "fill missing data only on the card");
        using var unavailable = new HttpClient(new Handler((_, _) => throw new HttpRequestException()));
        Assert.True(await BilibiliRoomPage.CompleteAsync(selected, signed, default, unavailable) == signed,
            "optional public page failure leaves selection intact");
        Assert.Passed("BiliLive host name from matching public page only, no session, query or private preview fallback");
        await TestRequestsAsync(selected, plain, signed);
        await CardAsync(folder, filled, snapshots);
        if (tools != null)
        {
            await PlaybackAsync(folder, tools, selected, signed, snapshots);
            await HlsBoundaryChecks.RunAsync(Path.Combine(folder, "moving"), tools);
        }
    }

    private static async Task CardAsync(string root, StreamInfo info, string? snapshots)
    {
        var prefs = new PreferenceStore(Path.Combine(root, "card", "prefs.json"));
        var window = CreateWindow(prefs, new FakeProbe((_, _) => Task.FromResult(info)));
        var jpeg = Poster();
        int calls = 0;
        using var client = new HttpClient(new Handler((request, _) =>
        {
            calls++;
            Assert.True(request.RequestUri?.AbsoluteUri == Cover && request.Headers.Referrer == null &&
                !request.Headers.Contains("Cookie") && request.Headers.Authorization == null, "cover privacy");
            var body = new ByteArrayContent(jpeg);
            body.Headers.ContentType = new("image/jpeg");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
        }));
        window.SetValue(CoverImage.ImageClientProperty, client);
        var site = window.Accounts.Import(AccountImport.FromText(Authorization), false);
        window.Board.Add(Link, site);
        await window.Board.WaitForIdleAsync();
        await Settle();
        var card = window.Board.Cards.Single();
        var tasks = Find<TaskView>(window, "TaskPage");
        var cover = CardPart<CoverImage>(tasks, card, "RoomCover");
        await Until(() => cover.Background is ImageBrush, "BiliLive cover");
        Assert.True(card.Title == Title && card.RecordingTitle == "授权直播 #01" && card.Source.Contains(Author) &&
            card.Source.Contains(site.Number) && calls == 1 && card.CanRecord && card.Selected?.Quality == "原画",
            "visible BiliLive room and distinct anonymous recording title");
        CaptureElement(CardPart<Border>(tasks, card, "CardFrame"), snapshots, "bilibili-room-preview", 1.5);
        window.Accounts.Remove(site);
        window.Board.InvalidateAccounts();
        await Settle();
        Assert.True(!card.CanRecord && card.Thumbnail == null && cover.Background == null &&
            !card.Source.Contains(Author) && card.Title != Title, "logout clears BiliLive details");
        window.Close();
        await Until(() => !window.IsVisible, "close BiliLive task card");
        Assert.Passed("WPF BiliLive authorized preview, anonymous recording title and clearing on logout");
    }
}
