using System.Text;
using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using Microsoft.Web.WebView2.Core;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static partial class WebSessionChecks
{
    private const string Ks = "https://live.kuaishou.com/u/room_123";
    private const string Tc = "https://twitcasting.tv/demo_123";
    private const string TcPlayer = "https://twitcasting.tv/streamserver.php?target=demo_123&mode=client&player=pc_web";

    private sealed class Website
    {
        public bool SignedIn, Blocked, Changed, Limited, Wrong, Offline, Denied, Ambiguous;
        public int Players;
        public string Html(AccountSite site, bool room)
        {
            if (site == AccountSite.TwitCastingWeb)
                return $$"""
                    <!doctype html><html><head><meta property="og:title" content="模拟电台">
                    <meta property="og:image" content="https://imagegw03.twitcasting.tv/fixture.jpg"></head>
                    <body data-is-onlive="true"><nav data-is-login="{{(SignedIn ? "true" : "false")}}"></nav>
                    <div data-broadcaster-name="电台主持" data-broadcaster-screen-name="demo_123" data-movie-id="5501"
                         data-is-private="{{(Blocked ? "true" : "false")}}"></div></body></html>
                    """;
            var data = new
            {
                user = new { isLogin = SignedIn, name = SignedIn ? "private-test-account" : "" },
                liveroom = new
                {
                    activeIndex = 0,
                    playList = new[] { new
                    {
                        isLiving = room,
                        errorType = new { type = Limited ? 2 : 0, title = Limited ? "请求过快" : "" },
                        author = new { id = "room_123", name = "测试播主", privacy = false },
                        liveStream = new
                        {
                            id = Changed ? "new-show" : "ks-test-1", caption = "快手测试画面", type = "live",
                            poster = "https://img.yximgs.com/fixture.jpg", isPrivate = Blocked,
                            playUrls = new[] { new { adaptationSet = new { representation = new[]
                            {
                                new { qualityType = "HIGH", bitrate = 2000, hidden = false, url = "https://live.yximgs.com/demo2.flv" },
                                new { qualityType = "STANDARD", bitrate = 1000, hidden = false, url = "https://live.yximgs.com/demo1.flv" },
                                new { qualityType = "SUPER", bitrate = 4000, hidden = true, url = "https://live.yximgs.com/hidden.flv" }
                            } } } }
                        }
                    } }
                }
            };
            return "<!doctype html><html><script>window.__INITIAL_STATE__ = " +
                System.Text.Json.JsonSerializer.Serialize(data) + "; (function(){return {}})()</script></html>";
        }

        public bool Respond(AccountSite site, string uri, ref string body, ref string headers)
        {
            if (site is AccountSite.HuyaWeb or AccountSite.DouyuWeb)
            {
                if (WebRooms.ChannelMedia(site, new Uri(uri)))
                {
                    Players++;
                    headers = "Content-Type: video/x-flv\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store\r\n";
                    body = "simulated media";
                }
                else body = ChannelHtml(site, uri is Huya or Douyu, this);
                return true;
            }
            if (site is not (AccountSite.KuaishouWeb or AccountSite.TwitCastingWeb)) return false;
            if (uri == TcPlayer)
            {
                Players++;
                headers = "Content-Type: application/json\r\nCache-Control: no-store\r\n";
                body = """
                    {"movie":{"id":5501,"live":true},"tc-hls":{"streams":{
                    "high":"https://hls.twitcasting.tv/5501/high.m3u8",
                    "medium":"https://hls.twitcasting.tv/5501/medium.m3u8",
                    "low":"https://hls.twitcasting.tv.example.com/5501/low.m3u8"}}}
                    """;
                if (Changed) body = body.Replace("5501", "5502");
            }
            else body = Html(site, uri is Ks or Tc);
            return true;
        }
    }

    private static async Task LoginSiteAsync(WebLoginWindow dialog, CoreWebView2 web, Website fixture)
    {
        var accept = Find<Button>(dialog, "AcceptButton");
        Click(accept);
        await Until(() => accept.IsEnabled || dialog.Accepted, "reject guest profile");
        Assert.True(!dialog.Accepted && Find<TextBlock>(dialog, "Status").Text.Contains("尚未登录") &&
            web.Settings.IsScriptEnabled, "guest cannot be added after a redirect");
        fixture.SignedIn = true;
        string target = dialog.Site switch
        {
            AccountSite.HuyaWeb => "https://passport.huya.com",
            AccountSite.DouyuWeb => "https://passport.douyu.com",
            AccountSite.KuaishouWeb => "https://www.kuaishou.com",
            _ => "https://www.twitcasting.tv"
        };
        web.Navigate(target + "/");
        await Until(() => accept.IsEnabled && Find<TextBlock>(dialog, "Origin").Text == target, "return from native sign-in");
    }

    private static async Task CheckSiteAsync(YtDlpProbe probe, Website fixture, LinkInput input, bool ks)
    {
        var site = input.Account!.Site;
        string url = ks ? Ks : Tc;
        Assert.True(input.Account.WebSignIn == WebSignIn.Confirmed && !input.Account.Remembered &&
            !input.Account.Accepts(new(ks ? Tc : Ks)) && !input.Account.Accepts(new(url + "/movie/12")) &&
            !input.Account.Accepts(new(url.Replace("https:", "http:"))) &&
            !input.Account.Accepts(new(url.Replace(".com/", ".com.bad.net/").Replace(".tv/", ".tv.bad.net/"))) &&
            WebRooms.Canonical(site, input.Address)?.AbsoluteUri == url &&
            !WebLoginWindow.IsRoom(site, new Uri(url + "?ref=1")), "strict channel path and query-free navigation");
        var info = await probe.InspectCardAsync(input, default, default);
        Assert.True(info.State == ProbeState.Live && info.Preview is { Covers.Count: 1 } preview &&
            preview.Channel == (ks ? "测试播主" : "电台主持") && preview.Title == (ks ? "快手测试画面" : "模拟电台") &&
            info.Title == null && info.Thumbnail == null && info.Formats is { Count: 2 } &&
            info.Formats[0].Quality == (ks ? "超清" : "高画质") &&
            info.Formats.All(f => WebRooms.MediaHost(site, f.Sources!.Video.Address)) &&
            !info.ToString().Contains("private-test-account"), $"{site} live projection {info.State} {info.Message}");
        fixture.Blocked = true;
        int before = fixture.Players;
        var blocked = await probe.InspectAsync(input, default);
        Assert.True(blocked.State == ProbeState.LoginRequired && blocked.Formats == null &&
            blocked.Preview == null && fixture.Players == before, "restricted player not requested");
        fixture.Blocked = false;
        fixture.Changed = true;
        var changed = await probe.InspectAsync(input, default);
        Assert.True(ks ? !info.Formats![0].Matches(changed.Formats![0]) :
            changed.Formats == null && changed.Preview == null, "reject a mismatched or changed broadcast");
        fixture.Changed = false;
        if (ks)
        {
            fixture.Limited = true;
            var limited = await probe.InspectAsync(input, default);
            Assert.True(limited.State == ProbeState.Failed && limited.Message.Contains("频率"), "respect rate limits");
            fixture.Limited = false;
        }
        Assert.Passed($"{site} guest refusal, site login, channel identity, cards, quality, protection and scoped media");
    }

    private static async Task SelectTargetAsync(WebLoginWindow dialog, string? snapshots)
    {
        var box = Find<ComboBox>(dialog, "TargetBox");
        Assert.True(box.IsVisible && box.SelectedIndex == 0 && box.Items.Count == 3,
            "only recognized public website names, one choice per site");
        double fullHeight = dialog.Height;
        var entries = box.Items.OfType<LoginTarget>().ToArray();
        Assert.True(entries.All(e => !e.ToString().Contains("private") && !e.Label.Contains("12345")),
            "suggestions contain no room details");
        box.SelectedItem = entries.Single(e => e.Domain == "bilibili.com");
        await Settle();
        Assert.True(dialog.Height <= 499 && dialog.Height <= fullHeight + 1 && !Find<TextBlock>(dialog, "Intro").Text.Contains("虎牙") &&
            Find<Button>(dialog, "BiliButton").IsVisible &&
            !Find<Button>(dialog, "DouyinButton").IsVisible && !Find<Button>(dialog, "YouTubeButton").IsVisible,
            "limit login and authorization to the selected site");
        CaptureElement(Find<Grid>(dialog, "Choose"), snapshots, "website-suggestion", 1.25,
            (System.Windows.Media.Brush)dialog.FindResource("Canvas"));
        box.SelectedIndex = 0;
        await Settle();
        Assert.True(Math.Abs(dialog.Height - fullHeight) < 1.1 && Find<Button>(dialog, "DouyinButton").IsVisible &&
            Find<Button>(dialog, "YouTubeButton").IsVisible,
            "all websites can be restored");
        box.SelectedItem = entries.Single(e => e.Domain == "twitch.tv");
        await Settle();
        Assert.True(dialog.Height <= dialog.MinHeight + 1 && !Find<Button>(dialog, "BiliButton").IsVisible &&
            Find<Button>(dialog, "FileButton").IsVisible,
            $"file-only target never offers an unrelated web login ({dialog.Height:F1}/{dialog.MinHeight:F1}, {Find<Button>(dialog, "BiliButton").IsVisible}, {Find<Button>(dialog, "FileButton").IsVisible})");
    }

    private static async Task CheckTargetAsync(MainWindow window, TextBox linkBox, Action open)
    {
        var invalid = LoginTarget.Suggest([null, new Uri("http://live.bilibili.com/10"),
            new Uri("https://live.bilibili.com.example.org/1"), new Uri("https://www.twitch.tv:8443/name"),
            new Uri("https://example.org/"), new Uri("https://user@www.twitch.tv/room")]);
        Assert.Equal(0, invalid.Count, "never suggest unrelated domains or insecure links");
        string links = Room + "?source=private\n" + Room + "\nhttps://www.twitch.tv/private";
        linkBox.Text = links;
        var previous = Find<ComboBox>(window, "AccountBox").SelectedIndex;
        int count = window.Accounts.Items.Count;
        await Settle();
        open();
        await Settle();
        window.ReadAuthorizationText = () => FirefoxFile;
        Click(Find<Button>(window, "PasteAccountButton"));
        Assert.True(Find<TextBlock>(window, "Validation").Text.Contains("只接受 Twitch"), "wrong account refused");
        window.ReadAuthorizationText = () => FirefoxFile.Replace("youtube.com", "twitch.tv");
        Click(Find<Button>(window, "PasteAccountButton"));
        Assert.True(Find<TextBlock>(window, "AccountFileHint").Text.Contains("Twitch"), "matching file accepted");
        Click(Find<Button>(window, "CancelButton"));
        await Settle();
        Assert.True(linkBox.IsVisible && linkBox.Text == links && previous == Find<ComboBox>(window, "AccountBox").SelectedIndex &&
            window.Accounts.Items.Count == count, "cancel returns to the same links and account without importing");
        Assert.Passed("website chooser by entered links, domain isolation, switching and cancellation");
    }

    private const string FirefoxFile = """
        [{"domain":".youtube.com","name":"Example","value":"synthetic","path":"/","session":true,
          "hostOnly":false,"storeId":"firefox-default","firstPartyDomain":"","partitionKey":null}]
        """;

    private static async Task CheckImportsAsync(MainWindow window, string root, string? snapshots, Action<string> choose)
    {
        int count = window.Accounts.Items.Count;
        choose("YouTubeButton");
        await Settle();
        Assert.True(Find<TextBlock>(window, "DialogTitle").Text.Contains("YouTube") &&
            !Find<RadioButton>(window, "DirectMode").IsVisible, "explicit file route for YouTube");
        window.ReadAuthorizationText = () => FirefoxFile.Replace("youtube.com", "twitch.tv");
        Click(Find<Button>(window, "PasteAccountButton"));
        Assert.True(Find<TextBlock>(window, "Validation").Text.Contains("只接受 YouTube") &&
            window.Accounts.Items.Count == count, "reject wrong platform");
        window.ReadAuthorizationText = () => FirefoxFile;
        Click(Find<Button>(window, "PasteAccountButton"));
        await Settle();
        Assert.True(Find<TextBlock>(window, "AccountFileHint").Text.Contains("YouTube"), "valid YouTube selection");
        CaptureElement(Find<Border>(window, "DialogFrame"), snapshots, "youtube-import", 1.25);
        Click(Find<Button>(window, "CancelButton"));
        choose("FileButton");
        var path = Path.Combine(root, "firefox-demo.json");
        File.WriteAllText(path, FirefoxFile.Replace("youtube.com", "twitcasting.tv"));
        window.DropAuthorization([path]);
        await Settle();
        Assert.True(Find<TextBlock>(window, "AccountFileHint").Text.Contains("TwitCasting") &&
            Find<TextBlock>(window, "FileTip").Text.Contains("Firefox"), "file import from the chooser");
        Click(Find<Button>(window, "CancelButton"));
        Assert.True(window.Accounts.Items.Count == count, "no account after cancelled preview");
        foreach (var data in new[] { FirefoxFile.Replace("\"firstPartyDomain\":\"\"", "\"firstPartyDomain\":\"other.com\""),
            FirefoxFile.Replace("\"partitionKey\":null", "\"partitionKey\":{}"),
            FirefoxFile.TrimEnd(']') + "," + FirefoxFile.TrimStart('[').Replace("firefox-default", "firefox-container-2")
                .Replace("Example", "Second") })
        {
            try { AccountImport.FromText(data); throw new Exception("unexpected partial account"); }
            catch (InvalidDataException e) { Assert.True(e.Message.StartsWith("JSON-0"), "non-sensitive partition warning"); }
        }
        Assert.Passed("YouTube import checks the selected site, Firefox-format upload, partition and container isolation");
    }
}
