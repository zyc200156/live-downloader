using System.Collections.Concurrent;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core.Douyin;

/// <summary>Only explicitly started, in-process test signals can supply a mock room.</summary>
internal static class DouyinDemo
{
    private static readonly ConcurrentDictionary<string, TestSignal> Active = new(StringComparer.Ordinal);
    internal static void Register(TestSignal signal) => Active.TryAdd(signal.Link, signal);
    internal static void Remove(TestSignal signal) => Active.TryRemove(signal.Link, out _);

    // Exercise the room parser. The placeholders below are always replaced with this signal's
    // two loopback playlists before a format leaves this method.
    private const string Fixture = """
        {"state":{"roomStore":{"roomInfo":{"web_rid":"1","room":{
          "id_str":"1","status":2,"title":"抖音离线样例","stream_url":{
            "hls_pull_url_map":{
              "SD1":"https://demo.douyincdn.com/test_ld.m3u8",
              "HD1":"https://demo.douyincdn.com/test_hd.m3u8"
            },
            "live_core_sdk_data":{"pull_data":{"options":{"qualities":[
              {"sdk_key":"ld","resolution":"320x180","fps":25},
              {"sdk_key":"hd","resolution":"640x360","fps":30}
            ]}}}
          }
        }}}}}
        """;

    public static StreamInfo? Inspect(LinkInput input)
    {
        if (input.Account != null || !input.Address.IsLoopback || !Active.TryGetValue(input.Key, out var signal))
            return null;
        if (signal.Ended) return new(ProbeState.Ended, "本机样例已结束，请移除后重新添加。");
        var info = DouyinPage.Read(Fixture, "1", false);
        if (info.State != ProbeState.Live || info.Formats?.Count != 2)
            return new(ProbeState.Failed, "无法读取抖音离线样例。");
        var local = info.Formats.Select(f => f with
        {
            Codec = "MPEG-4",
            AudioCodec = "AAC",
            Sources = new(new MediaTrack(new Uri(input.Address, f.Height == 360 ? "large/clock.m3u8" : "clock.m3u8"),
                true, null, null, null), null)
        }).ToArray();
        return info with { Formats = local };
    }
}
