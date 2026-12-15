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
        public bool SignedIn, Blocked, Changed, Limited;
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
        string target = dialog.Site == AccountSite.KuaishouWeb ? "https://www.kuaishou.com" : "https://www.twitcasting.tv";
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
