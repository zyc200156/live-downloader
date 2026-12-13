using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media;
using LiveDownloader.App;
using LiveDownloader.App.Controls;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static partial class WebsiteChecks
{
    private const string Live = "https://www.twitch.tv/synthetic";
    private const string Cover = "https://static-cdn.jtvnw.net/previews-ttv/test.jpg";
    private const string Title = "山间日落 · 音乐直播";
    private const string Host = "演示频道";
    internal const string Json = """
        {
            "extractor_key":"TwitchStream","id":"test-broadcast","webpage_url":"https://www.twitch.tv/synthetic",
            "live_status":"is_live","availability":"public","title":"山间日落 · 音乐直播","channel":"","uploader":"演示频道",
            "thumbnail":"https://example.org/hidden?token=private","thumbnails":[
                {"url":"https://static-cdn.jtvnw.net/previews-ttv/test.jpg"},{"url":"http://example.org/cover.jpg"},
                {"url":"https://127.0.0.1/ignore.jpg"},{"url":"https://localhost/private.jpg"}],
            "formats":[
                {"format_id":"source","format_note":"source","height":1080,"width":1920,"fps":60,"protocol":"m3u8_native",
                 "url":"https://example.org/a.m3u8?v=old","vcodec":"h264","http_headers":{"Cookie":"do-not-relay"}},
                {"format_id":"low","format_note":"高清","height":1080,"width":1920,"fps":60,"protocol":"m3u8_native",
                 "url":"https://example.org/b.m3u8","vcodec":"h264"},
                {"format_id":"a","tbr":1400,"format_note":"private-note","protocol":"m3u8","url":"https://example.org/c.m3u8"},
                {"format_id":"b","tbr":800,"protocol":"m3u8","url":"https://example.org/d.m3u8"},
                {"format_id":"c","has_drm":true,"height":2160,"url":"https://example.org/e.m3u8"}
            ]
        }
        """;

    private sealed class Posters(byte[] jpeg) : HttpMessageHandler
    {
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.AbsoluteUri != Cover || request.Headers.Referrer != null ||
                request.Headers.Contains("Cookie") || request.Headers.Authorization != null) throw new InvalidOperationException();
            Interlocked.Increment(ref Count);
            var body = new ByteArrayContent(jpeg);
            body.Headers.ContentType = new("image/jpeg");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
        }
    }

    private static async Task CardsAsync(string root, string? snapshots)
    {
        string json = Json;
        var prefs = new PreferenceStore(Path.Combine(root, "site-card", "prefs.json"));
        var window = CreateWindow(prefs, new FakeProbe((input, _) => Task.FromResult(ProbeReader.Read(json, "", 0, input))));
        using var posters = new Posters(Poster());
        using var client = new HttpClient(posters);
        window.SetValue(CoverImage.ImageClientProperty, client);
        var account = window.Accounts.Import(AccountImport.FromText(Header + Row("twitch.tv")), false);
        if (!LinkInput.TryCreate(Live, out var plain)) throw new InvalidOperationException();
        var chosen = plain.WithAccount(account);
        StreamInfo Parse(string data) => ProbeReader.Read(data, "", 0, chosen);
        var info = Parse(json);
        var visible = ProbeReader.Read(json, "", 0, plain);
        Assert.True(info.Preview is { Title: Title, Channel: Host, Covers.Count: 1 } &&
            visible.Preview?.Title == Title && info.Title == null && info.Channel == null && info.Thumbnail == null &&
            !JsonSerializer.Serialize(info).Contains("jtvnw.net") && !info.ToString().Contains(Title), "only a transient preview");
        Assert.True(info.Formats is { Count: 4 } && info.Formats.Select(f => f.Label)
            .SequenceEqual(visible.Formats!.Select(f => f.Label)) && info.Formats.All(f => !f.Label.Contains("private")) &&
            info.Formats.First().Label.Contains("原画") && info.Formats.Last().Label.Contains("800 kbps"),
            "named qualities and bitrate-only tiers are distinct for both modes");
        var before = info.Formats!.First();
        Assert.True(Parse(json.Replace("v=old", "v=new")).Formats!.First().Matches(before) &&
            !Parse(json.Replace("test-broadcast", "other-broadcast")).Formats!.First().Matches(before),
            "address renewal stays on the same broadcast");
        foreach (var invalid in new[] { json.Replace("public", "private"), json.Replace("public", "subscriber_only"),
            json.Replace("public", "needs_auth"), json.Replace("is_live", "is_upcoming"),
            json.Replace("www.twitch.tv", "www.youtube.com"), json.Replace(Live, "https://example.org/"),
            json.Replace("TwitchStream", "BiliLive"), json.Replace("is_live", "was_live") })
            Assert.True(Parse(invalid).Preview == null, "no private, unrelated or inactive room previews");
        var unsafeText = Parse(json.Replace(Title, "SESSDATA=private").Replace(Host, "https://private.invalid/"));
        Assert.True(unsafeText.Preview is { Title: null, Channel: null }, "reject secret-shaped fields before display");
        var yt = window.Accounts.Import(AccountImport.FromText(Header + Row("youtube.com")), false);
        if (!LinkInput.TryCreate("https://www.youtube.com/watch?v=synthetic", out var youtube)) throw new InvalidOperationException();
        var ytInfo = ProbeReader.Read(json.Replace(Live, youtube.Address.AbsoluteUri).Replace("TwitchStream", "Youtube")
            .Replace(Cover, "https://i.ytimg.com/vi/test/hqdefault_live.jpg?sqp=demo"), "", 0, youtube.WithAccount(yt));
        Assert.True(ytInfo.Preview?.Covers.Single().AbsoluteUri == "https://i.ytimg.com/vi/test/hqdefault_live.jpg",
            "use the public thumbnail without query data");
        Assert.Passed("website and YouTube room metadata, safe quality names, original broadcast, restricted and cross-site cases");

        window.Board.Add(Live, account);
        await window.Board.WaitForIdleAsync();
        await Settle();
        var card = window.Board.Cards.Single();
        var tasks = Find<TaskView>(window, "TaskPage");
        var cover = CardPart<CoverImage>(tasks, card, "RoomCover");
        await Until(() => cover.Background is ImageBrush, "website cover");
        Assert.True(card.Title == Title && card.RecordingTitle == "授权直播 #01" && card.RoomTitle == Title &&
            card.Source.Contains(Host) && card.Source.Contains(account.Number) && posters.Count == 1 && card.CanRecord,
            "display title independent from the default recording name");
        CaptureElement(CardPart<Border>(tasks, card, "CardFrame"), snapshots, "website-room-preview", 1.5);
        json = json.Replace(Title, "更新后的标题").Replace("v=old", "v=new");
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        Assert.True(card.Title == "更新后的标题" && card.CanRecord, "refresh current room");
        window.Accounts.Remove(account);
        window.Board.InvalidateAccounts();
        await Settle();
        Assert.True(!card.CanRecord && card.Thumbnail == null && cover.Background == null &&
            !card.Source.Contains(Host) && card.Title != "更新后的标题", "logout clears all room details");
        window.Close();
        await Until(() => !window.IsVisible, "close website card");
        Assert.Passed("WPF website card with anonymous cover request, title, channel, refresh, naming and logout");
    }
}
