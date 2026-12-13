using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Douyin;

namespace LiveDownloader.Tests;

internal static partial class DouyinChecks
{
    // Fabricated addresses. HTTP spellings in the page must become HTTPS before use.
    private const string AlternateHls = "http://pull-hls-node1.douyinliving.com/live/fixture_hd.m3u8?test=local-only";
    private const string AlternateFlv = "http://pull-flv-node1.douyinliving.com/live/fixture_hd.flv?test=local-only";

    private static object BitrateMap(bool equal = false)
    {
        object Option(string key, int bitrate) => new { sdk_key = key, resolution = "1280x720", fps = 24,
            v_codec = 264, v_bit_rate = equal ? 3000000 : bitrate, disable = 0 };
        string LinkFor(string url, string tier) => url.Replace("_hd.", "_" + tier + ".");
        object Tiers(string url) => new { FULL_HD1 = LinkFor(url, "origin"), HD1 = url,
            SD2 = LinkFor(url, "sd"), SD1 = LinkFor(url, "ld"), HD = url };
        return new { flv_pull_url = Tiers(AlternateFlv), hls_pull_url_map = Tiers(AlternateHls),
            live_core_sdk_data = new { pull_data = new { stream_data = "[]", options = new { qualities = new[] {
                Option("origin", 6200000), Option("hd", 4500000), Option("sd", 3000000),
                new { sdk_key = "ld", resolution = "853x480", fps = 24, v_codec = 264, v_bit_rate = 1600000, disable = 0 }
            } } } } };
    }

    private static void CheckPlaybackNodes()
    {
        foreach (string host in new[] { "pull-hls-node1", "PULL-FLV-Test-2" })
            Assert.True(DouyinLink.MediaHost(new Uri("https://" + host + ".douyinliving.com/live/file")), "playback host");
        foreach (string invalid in new[] { "http://pull-hls-1.douyinliving.com/a", "https://douyinliving.com/",
            "https://www.douyinliving.com/", "https://pull-hls-.douyinliving.com/", "https://pull-flv--a.douyinliving.com/",
            "https://pull-hls-a.b.douyinliving.com/", "https://pull-hls-x.douyinliving.com.example.test/",
            "https://pull-hls-x.douyinliving.com:444/live", "https://user@pull-flv-x.douyinliving.com/live",
            "https://pull-flv-x.douyinliving.com/live#fragment", "https://fake-pull-hls-x.douyinliving.com/live" })
            Assert.True(!DouyinLink.MediaHost(new Uri(invalid)), "unexpected host, scheme, port or fragment rejected");
        var sample = Page(streams: BitrateMap());
        var result = DouyinPage.Read(sample, Number, true);
        var choices = result.Formats!;
        Assert.True(result.State == ProbeState.Live && result.Title == null && result.Channel == null &&
            choices.Count == 8 && choices.Count(f => f.Container == "HLS") == 4 &&
            choices.Count(f => f.Container == "FLV") == 4 && choices.Select(f => f.Label).Distinct().Count() == 8 &&
            choices.All(f => f.Sources!.Video.Address.Scheme == "https" && !f.Label.Contains("local-only")),
            "four distinct bitrates per protocol, aliases removed, private HTTPS choices");
        var high = choices.Single(f => f.Container == "HLS" && f.Bitrate == 4500);
        var lower = choices.Single(f => f.Container == "HLS" && f.Bitrate == 3000);
        Assert.True(high.Label.Contains("4500 kbps") && lower.Label.Contains("3000 kbps") && !high.Matches(lower),
            "same dimensions do not merge different bitrates");
        var refreshed = DouyinPage.Read(sample.Replace("node1.", "node2.").Replace("local-only", "fresh"), Number, false);
        Assert.True(refreshed.Formats!.Count(high.Matches) == 1, "refresh identifies exactly the selected tier");
        var tied = DouyinPage.Read(Page(streams: BitrateMap(true)), Number, false).Formats!;
        Assert.True(tied.Select(f => f.Label).Distinct().Count() == 8 && tied.Any(f => f.Label.Contains("档位")),
            "identical published specifications still show distinct choices");
        Assert.Passed("Douyin alternate HLS and FLV hosts, HTTPS scope, distinct same-size bitrates and stable recheck");

        StreamInfo Web(object streams, object web, string id = Number) => DouyinPage.Read(JsonSerializer.Serialize(new
        {
            roomStore = new { roomInfo = new { web_rid = id, room = new { status = 2, id_str = "456", stream_url = streams },
                web_stream_url = web } }
        }), Number, true);
        Assert.True(Web(new { }, Maps()).Formats?.Count == 2, "empty stream map uses the same room's web map");
        Assert.True(Web(new { }, Maps(), "777") == DouyinProbe.InvalidRoom, "no different room");
        Assert.True(Web(new { is_encrypted = true }, Maps()) == DouyinProbe.Restricted &&
            Web(new { }, new { is_paid = true }) == DouyinProbe.Restricted &&
            Web(new { }, new { need_login = true }).State == ProbeState.LoginRequired, "primary and alternate checks");
        var empty = Web(new { }, new { });
        var bad = Web(new { hls_pull_url = "https://other.example.invalid/private" }, Maps());
        var off = Web(new { live_core_sdk_data = new { pull_data = new { options = new { qualities = new[] {
            new { sdk_key = "hd", disable = 1 } } } } }, flv_pull_url = new { HD1 = AlternateFlv } }, Maps());
        Assert.True(empty.State == ProbeState.NoFormats && empty.Message.StartsWith("DY-01") &&
            bad.State == ProbeState.NoFormats && bad.Message.StartsWith("DY-02") && !bad.Message.Contains("private") &&
            off.State == ProbeState.NoFormats && off.Message.StartsWith("DY-03"), "specific errors, no unsafe fallback");
        Assert.Passed("Douyin same-room web fallback, no replacement for rejected variants, access restrictions and DY diagnostics");
    }
}
