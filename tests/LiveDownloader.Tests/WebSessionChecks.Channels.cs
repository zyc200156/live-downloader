using System.Text;
using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.Tests;

internal static partial class WebSessionChecks
{
    private const string Huya = "https://www.huya.com/123456";
    private const string Douyu = "https://www.douyu.com/567890";

    private static string ChannelHtml(AccountSite site, bool room, Website status)
    {
        bool hy = site == AccountSite.HuyaWeb;
        string header = hy ? "HeaderDynamic--sample" : "Header-login-wrap";
        string guest = hy ? "LoginHd--sample" : "UnLogin";
        var shell = $"<!doctype html><html><body><div class='{header}'>" + (status.SignedIn
            ? "<button>退出登录</button>" : $"<a class='{guest}'>登录</a>") + "</div>";
        if (!room || !status.SignedIn) return shell + "</body></html>";
        int start = status.Changed ? 1900000021 : 1900000001;
        string media;
        if (hy)
        {
            var state = new { profileRoom = status.Wrong ? 123457 : 123456, liveId = "3456789", startTime = start,
                isOn = !status.Offline, isOff = status.Offline, isPayRoom = status.Blocked ? 1 : 0, isReplay = false,
                isRedirectHuya = 0, screenshot = "https://anchorpost.msstatic.com/fixture.jpg" };
            shell += "<h2 id='J_roomTitle'>模拟虎牙直播</h2><div class='host-info'><h3 class='host-name'>测试主播</h3></div>" +
                "<script>window.TT_ROOM_DATA=" + JsonSerializer.Serialize(state) + ";</script>";
            media = "https://cdn.flv.huya.com/live/3456789.flv";
        }
        else
        {
            var state = new { roomInfo = new { room = new { room_id = status.Wrong ? 567891 : 567890, show_time = start,
                show_status = status.Offline ? 2 : 1, vipId = status.Blocked ? 1 : 0, isVip = 0, ban_display = 0,
                room_name = "演示 { } 和 \"引号\"", coverSrc = "https://rpic.douyucdn.cn/fixture.jpg" } } };
            shell += "<h1 class='roomName__test'>模拟斗鱼直播</h1><h3 class='anchorName__test'>测试主播</h3>" +
                "<script>self.__next_f=[];</script><script>self.__next_f.push([1," +
                JsonSerializer.Serialize("1:[3," + JsonSerializer.Serialize(state) + "]") + "])</script>";
            media = "https://cdn.douyucdn.cn/live/567890demo.flv";
        }
        if (status.Offline || status.Blocked || status.Wrong) return shell + "</body></html>";
        // A local WebView2 response provides a simulated video element, never external media.
        return shell + $$"""
            <video width="320" height="180"></video>
            <script>
            const v=document.querySelector('video');
            const load=[fetch('{{media}}?example=demo-only')];
            if({{(status.Ambiguous ? "true" : "false")}}) load.push(fetch('{{media.Replace(".flv", "-other.flv")}}'));
            Promise.all(load).then(function(responses){
                if(responses.every(r => r.ok)) Object.defineProperties(v,{
                    readyState:{value:3},paused:{value:false},videoWidth:{value:320},videoHeight:{value:180}
                });
            });
            </script></body></html>
            """;
    }

    private static async Task CheckChannelAsync(YtDlpProbe probe, LinkInput input, Website fixture)
    {
        var site = input.Account!.Site;
        bool hy = site == AccountSite.HuyaWeb;
        string expected = hy ? Huya : Douyu;
        Assert.True(WebRooms.Canonical(site, input.Address)?.AbsoluteUri == expected &&
            input.Account.WebSignIn == WebSignIn.Confirmed && !input.Account.Remembered &&
            !input.Account.Accepts(new(hy ? Douyu : Huya)) && !input.Account.Accepts(new(expected + "/video")) &&
            !input.Account.Accepts(new(expected.Replace("www.", "login."))) &&
            !input.Account.Accepts(new(expected.Replace("https:", "http:"))), "first-party HTTPS numeric rooms only");
        Assert.True(!WebRooms.ChannelMedia(site, new("https://media.flv.huya.com.evil.test/demo.flv")) &&
            !WebRooms.ChannelMedia(site, new("https://cdn.douyucdn.cn:8843/live/1234.flv")) &&
            !WebRooms.ChannelMedia(site, new("https://cdn.flv.huya.com/live/test.m3u8")), "dynamic media scope");
        var ok = await probe.InspectCardAsync(input, default, default);
        Assert.True(ok.State == ProbeState.Live && ok.Formats is { Count: 1 } formats && formats[0].Height == 180 &&
            formats[0].Quality == "网页当前画质" && formats[0].Container == "FLV" &&
            ok.Preview is { Channel: "测试主播", Covers.Count: 1 } && ok.Title == null &&
            !JsonSerializer.Serialize(ok).Contains("demo-only"),
            $"{site} verified player, state={ok.State} calls={fixture.Players} {ok.Message}");
        fixture.Changed = true;
        var changed = await probe.InspectAsync(input, default);
        Assert.True(changed.Formats is { Count: 1 } && !changed.Formats[0].Matches(ok.Formats![0]), $"{site} new live event {changed.State}, {changed.Message}, calls {fixture.Players}");
        fixture.Changed = false;
        fixture.Blocked = true;
        var denied = await probe.InspectCardAsync(input, default, default);
        Assert.True(denied.State == ProbeState.LoginRequired && denied.Preview == null && denied.Formats == null, "reject paid room");
        fixture.Blocked = false;
        fixture.Wrong = true;
        Assert.Equal(ProbeState.NoFormats, (await probe.InspectAsync(input, default)).State, "reject unrelated room");
        fixture.Wrong = false;
        fixture.Offline = true;
        Assert.Equal(ProbeState.Upcoming, (await probe.InspectAsync(input, default)).State, "offline is not live");
        fixture.Offline = false;
        fixture.Denied = true;
        int count = fixture.Players;
        var refused = await probe.InspectAsync(input, default);
        Assert.True(refused.State == ProbeState.LoginRequired && refused.Formats == null && fixture.Players == count + 1,
            "terminal player 403 without switching to anonymous mode");
        fixture.Denied = false;
        fixture.Limited = true;
        count = fixture.Players;
        var limited = await probe.InspectAsync(input, default);
        Assert.True(limited.State == ProbeState.Failed && limited.Message.Contains("频率") &&
            limited.Formats == null && fixture.Players == count + 1, $"{site} respect player rate limits, {limited.State} {limited.Message}, calls={fixture.Players-count}");
        fixture.Limited = false;
        fixture.Ambiguous = true;
        count = fixture.Players;
        var mixed = await probe.InspectAsync(input, default);
        Assert.True(mixed.State == ProbeState.NoFormats && mixed.Preview == null && mixed.Formats == null &&
            fixture.Players == count + 2, "never guess between simultaneous media paths");
        fixture.Ambiguous = false;
        var repeat = await Task.WhenAll(probe.InspectAsync(input, default), probe.InspectAsync(input, default));
        Assert.True(repeat.All(info => info.Formats is { Count: 1 } set && set[0].Matches(ok.Formats![0])),
            "serialized probes must not reuse a previous response or denial");
        Assert.Passed($"{site} verified sign-in, active player, current channel, card, offline, protected room, new event and denial");
    }
}
