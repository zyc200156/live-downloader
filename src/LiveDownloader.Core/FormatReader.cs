using System.Text.Json;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core;

internal static class FormatReader
{
    public static IReadOnlyList<StreamFormat> Read(JsonElement root, bool authorized = false,
        Uri? bilibili = null, string? broadcast = null)
    {
        if (!root.TryGetProperty("formats", out var list) || list.ValueKind != JsonValueKind.Array)
            return [];

        var candidates = list.EnumerateArray().Where(Usable).ToList();
        // yt-dlp exposes adaptive video and audio as separate entries. Avoid offering silent video.
        var audio = candidates.Where(f => f.Text("vcodec") == "none" && f.Text("acodec") != "none")
            .OrderByDescending(f => f.Number("language_preference") ?? -1)
            .ThenByDescending(f => f.Number("abr") ?? f.Number("tbr"))
            .ToList();
        var formats = new List<StreamFormat>();
        foreach (var f in candidates)
        {
            var video = f.Text("vcodec");
            if (video == "none" || f.Text("resolution") == "audio only")
                continue;

            string? audioId = null;
            string? audioCodec = f.Text("acodec");
            MediaTrack? audioTrack = null;
            if (f.Text("acodec") == "none")
            {
                var track = audio.FirstOrDefault(a => a.Text("protocol") == f.Text("protocol") &&
                    a.Text("manifest_url") == f.Text("manifest_url"));
                // Do not combine tracks from unrelated manifests.
                if (track.ValueKind == JsonValueKind.Undefined)
                    track = audio.FirstOrDefault(a => a.Text("manifest_url") is null && f.Text("manifest_url") is null);
                audioId = track.Text("format_id");
                if (audioId == null)
                    continue;
                audioTrack = Source(track, root, authorized, bilibili);
                audioCodec = track.Text("acodec");
            }

            var fps = f.Number("fps");
            string quality = bilibili != null ? BilibiliLive.Quality(f) :
                broadcast != null ? WebsiteRoom.Quality(f) :
                authorized ? "" : Metadata.Display(f.Text("format_note"), 22) ?? "";
            formats.Add(new StreamFormat(f.Text("format_id")!, audioId, Pixels(f, "width"), Pixels(f, "height"),
                fps is > 0 and <= 1000 ? fps : null, quality,
                Codec(video), Container(f), f.Number("quality") ?? -1, f.Number("tbr") ?? 0)
            {
                Sources = new MediaPair(Source(f, root, authorized, bilibili), audioTrack),
                WebsiteBroadcast = broadcast,
                VariantHint = (bilibili != null || broadcast != null) && Pixels(f, "height") != null ? quality : "",
                AudioCodec = audioCodec?.Split('.')[0].ToLowerInvariant() switch
                {
                    "aac" or "mp4a" => "AAC", "mp3" => "MP3", "ac3" or "ac-3" => "AC3", _ => ""
                }
            });
        }

        // Mirror CDNs may repeat identical formats with different source IDs.
        return formats.OrderByDescending(f => f.Height ?? 0)
            .ThenByDescending(f => f.Fps ?? 0)
            .ThenByDescending(f => f.Rank)
            .ThenByDescending(f => f.Bitrate)
            .ThenByDescending(f => f.Codec == "H.264")
            .DistinctBy(f => f.Label)
            .ToList();
    }

    private static MediaTrack Source(JsonElement format, JsonElement root, bool authorized, Uri? bilibili)
    {
        string? Header(string key)
        {
            if (authorized && bilibili == null) return null;
            var value = format.TryGetProperty("http_headers", out var local) ? local.Text(key) : null;
            value ??= root.TryGetProperty("http_headers", out var shared) ? shared.Text(key) : null;
            return value is { Length: > 0 and <= 2048 } && !value.Any(char.IsControl) ? value : null;
        }
        var address = new Uri(format.Text("url")!);
        bool isHls = format.Text("protocol") is "m3u8_native" or "m3u8" ||
            address.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
        if (bilibili != null)
            return new(address, isHls, BilibiliLive.ParserAgent(Header("User-Agent")), null, null)
            {
                BilibiliPage = bilibili
            };
        return new(address, isHls, Header("User-Agent"), Header("Referer"), Header("Origin"));
    }

    private static bool Usable(JsonElement f) =>
        f.ValueKind == JsonValueKind.Object &&
        !f.IsTrue("has_drm") && f.Text("has_drm") != "maybe" &&
        !string.IsNullOrWhiteSpace(f.Text("format_id")) &&
        f.Text("ext") != "mhtml" && f.Text("protocol") != "mhtml" &&
        Uri.TryCreate(f.Text("url"), UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 &&
        uri.Scheme is "https" or "http";

    private static int? Pixels(JsonElement f, string key) =>
        f.Number(key) is double n and > 0 and <= 65536 ? (int)n : null;

    private static string Codec(string? name) => name?.Split('.')[0].ToLowerInvariant() switch
    {
        "avc" or "avc1" or "h264" => "H.264",
        "mp4v" or "mpeg4" => "MPEG-4",
        "hvc1" or "hev1" or "hevc" or "h265" => "H.265",
        "vp09" or "vp9" => "VP9",
        "av01" or "av1" => "AV1",
        _ => ""
    };

    private static string Container(JsonElement f) => f.Text("protocol") switch
    {
        "m3u8_native" or "m3u8" => "HLS",
        "http_dash_segments" or "dash" => "DASH",
        _ => f.Text("ext") switch { "flv" => "FLV", "mp4" => "MP4", "webm" => "WebM", _ => "" }
    };
}
