using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Douyin;
using static LiveDownloader.Tests.AccountChecks;

namespace LiveDownloader.Tests;

internal static partial class DouyinChecks
{
    private const string Number = "123456789012";
    private const string Room = "https://live.douyin.com/" + Number;
    private const string Hls = "https://pull-hls-test.douyincdn.com/live/fixture_hd.m3u8?test=local-only";
    private const string Flv = "https://pull-flv-test.douyincdn.com/live/fixture_hd.flv?test=local-only";
    private const string AccountText = FileHeader + ".douyin.com\tTRUE\t/\tTRUE\t0\tLD_Demo\t" + Dummy + "\n";
    private static readonly LinkInput Input = Link(Room);

    internal static string Page(int status = 2, string room = Number, string session = "456", object? streams = null,
        int paid = 0, bool login = false)
    {
        streams ??= Maps();
        var data = new
        {
            web_rid = room,
            room = new
            {
                status, id_str = session, title = "自制音画", owner = new { nickname = "模拟直播间" },
                stream_url = streams, paid_live_data = new { paid_type = paid }, login_required = login
            }
        };
        var state = new { state = new { roomStore = new { roomInfo = data }, streamStore = new { } } };
        var chunk = "d:" + JsonSerializer.Serialize(new object[] { "$", 0, state }) + "\n";
        return "<html><script>self.__pace_f.push([1," + JsonSerializer.Serialize(chunk) + "])</script></html>";
    }

    private static object Maps(string resolution = "320x180") => new
    {
        flv_pull_url = new { FULL_HD1 = Flv, HD1 = Flv },
        hls_pull_url_map = new { HD1 = Hls, FULL_HD1 = Hls },
        hls_pull_url = Hls,
        live_core_sdk_data = new
        {
            pull_data = new
            {
                stream_data = "[]",
                options = new
                {
                    qualities = new[] { new { sdk_key = "hd", resolution, fps = 25, v_codec = 264, v_bit_rate = 900000, disable = 0 } }
                }
            }
        }
    };

    internal static async Task RunAsync(string root, string? tools, string? parser, string? snapshots)
    {
        CheckLinks();
        CheckPages();
        CheckPlaybackNodes();
        CheckRoomPreview();
        CheckTextRecords();
        await RefreshAsync(root);
        await PreviewWindowAsync(root, snapshots);
        await RequestsAsync(root);
        await WindowAsync(root, snapshots);
        if (tools != null && parser != null)
        {
            await MediaAsync(root, tools, parser);
            await DemoAsync(root, tools, parser, snapshots);
        }
    }

    private static void CheckLinks()
    {
        Assert.Equal(Room, Link(Room + "/?tracking=discard#anchor").Key, "canonical numbered room");
        Assert.Equal(Room, Link("复制打开抖音 " + Room + "?from=share 打开直播").Address.AbsoluteUri, "single share text");
        Assert.Equal("https://v.douyin.com/Demo1/", Link("抖音 https://v.douyin.com/Demo1/?share=1 打开").Key,
            "only short share path retained");
        Assert.True(!LinkInput.TryCreate(Room + " https://example.test/", out _), "ambiguous share text");
        foreach (var wrong in new[] { "http://live.douyin.com/1", "https://live.douyin.com/123/title",
            "https://live.douyin.com:8443/123", "https://live.douyin.com.example.test/123",
            "https://live.douyin.com/", "https://live.douyin.com/１２３", "https://live.douyin.com/123456789012345678901" })
            Assert.True(DouyinLink.Number(new Uri(wrong)) == null, "invalid room");
        foreach (var wrong in new[] { "http://pull.douyincdn.com/1", "https://pull.douyincdn.com.evil.test/1",
            "https://login@pull.douyincdn.com/1", "https://localhost/1", "https://pull.douyincdn.com:444/1" })
            Assert.True(!DouyinLink.MediaHost(new Uri(wrong)), "invalid media host");
        Assert.Passed("Douyin desktop room identity, bounded share text, untrusted media and nonstandard ports");
    }

    private static void CheckPages()
    {
        static StreamInfo Read(string page, bool authorized = false) => DouyinPage.Read(page, Number, authorized);
        StreamInfo publicRoom = Read(Page());
        Assert.True(publicRoom.State == ProbeState.Live && publicRoom.Title == "自制音画" &&
            publicRoom.Channel == "模拟直播间" && publicRoom.Formats?.Count == 2, "decode escaped room data and aliases");
        var selected = publicRoom.Formats!.First();
        Assert.True(selected.Container == "HLS" && selected.Height == 180 && selected.Width == 320 &&
            selected.Fps == 25 && selected.Codec == "H.264" && selected.Bitrate == 900, "SDK tier suffix");
        Assert.True(!selected.Matches(Read(Page(session: "999")).Formats!.First()), "do not join a new broadcast");
        Assert.True(selected.Matches(Read(Page().Replace("local-only", "renewed")).Formats!.First()),
            "same broadcast can refresh expiring URLs");
        var hidden = Read(Page(), true);
        Assert.True(hidden.Title == null && hidden.Channel == null && hidden.Thumbnail == null &&
            !selected.ToString().Contains("local-only"), "private media and titles");
        var raw = JsonSerializer.Serialize(new { roomStore = new { roomInfo = new { web_rid = Number,
            room = new { status = "2", stream_url = new { hls_pull_url = Hls } } } } });
        var older = Read("<script id=\"RENDER_DATA\">" + Uri.EscapeDataString(raw) + "</script>");
        Assert.True(older.Formats!.Single().Height == null && older.Formats!.Single().Fps == null,
            "older encoded render data has no invented dimensions");
        var values = new { data = new { origin = new { main = new { hls = Hls, flv = Flv,
            sdk_params = JsonSerializer.Serialize(new { resolution = "720x1280", fps = "29.97", VCodec = "h264", ACodec = "aac" })
        } } } };
        var detail = Read(Page(streams: new { live_core_sdk_data = new { pull_data = new { stream_data = JsonSerializer.Serialize(values) } } }));
        Assert.True(detail.Formats?.Count == 2 && detail.Formats[0].Label.Contains("720 × 1280") &&
            detail.Formats[0].AudioCodec == "AAC" && detail.Formats[0].Fps == 29.97, "nested SDK metadata and portrait video");
        Assert.Passed("Douyin escaped state, render data, SDK options, portrait sizes, aliases and changed broadcast identity");

        Assert.Equal(ProbeState.Upcoming, Read(Page(1)).State, "before a live broadcast");
        Assert.Equal(ProbeState.Ended, Read(Page(4)).State, "ended");
        Assert.Equal(ProbeState.Unknown, Read(Page(9)).State, "unknown status");
        Assert.Equal(ProbeState.Invalid, Read(Page(room: "333")).State, "another room");
        Assert.Equal(ProbeState.LoginRequired, Read(Page(login: true)).State, "needs login");
        Assert.True(Read(Page(paid: 1), true) == DouyinProbe.Restricted, "paid stream remains unavailable");
        Assert.True(Read("<title>安全验证</title>") == DouyinProbe.Restricted, "challenge page");
        Assert.True(Read("{}").Formats == null && Read("<script>self.__pace_f.push([1,roomStore])</script>").Formats == null,
            "unknown markup fails closed");
        Assert.True(Read(Page(streams: new { is_encrypted = true, hls_pull_url = Hls })) ==
            DouyinProbe.Restricted, "encrypted page rejected");
        foreach (string invalid in new[] { "https://invalid.example.test/foo.flv", "http://127.0.0.1:2222/media",
            "https://bad.douyincdn.com:123/foo", "https://x.douyincdn.com.evil.test/foo" })
            Assert.Equal(ProbeState.NoFormats, Read(Page(streams: new { flv_pull_url = new { HD1 = invalid } })).State,
                "unsafe stream URL rejected");
        var disabled = new { flv_pull_url = new { HD1 = Flv }, live_core_sdk_data = new { pull_data = new {
            options = new { qualities = new[] { new { sdk_key = "hd", disable = 1 } } } } } };
        Assert.Equal(ProbeState.NoFormats, Read(Page(streams: disabled)).State, "disabled variant cannot come back via alias");
        Assert.Passed("Douyin status, login, challenge, paid, disabled, malformed, encrypted and cross-room sources");
    }
}
