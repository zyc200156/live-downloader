using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core;

/// <summary>Use only the current, unlocked room and the unencrypted renditions actually
/// supplied by the room and its player. An advertised quality number isn't a playable stream.</summary>
public static class BilibiliWebRoom
{
    private static readonly StreamInfo Missing = new(ProbeState.NoFormats,
        "哔哩哔哩网页没有提供可用的直播格式。请核对直播间，或用单站点授权文件重新解析。");
    private static readonly StreamInfo Restricted = new(ProbeState.LoginRequired,
        "直播间未开放、受保护或需要额外授权，无法使用本次网页会话。");

    private static JsonElement Field(this JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;

    private static IEnumerable<JsonElement> Children(JsonElement node) =>
        node.ValueKind == JsonValueKind.Array ? node.EnumerateArray() : [];

    private static bool Unset(JsonElement value) => value.ValueKind is JsonValueKind.Undefined or
        JsonValueKind.Null or JsonValueKind.False || value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n == 0;

    private static bool Protected(JsonElement node) =>
        !Unset(node.Field("is_paid")) || !Unset(node.Field("is_paid_live")) || !Unset(node.Field("need_pay")) ||
        !Unset(node.Field("is_private")) || !Unset(node.Field("is_encrypted")) || !Unset(node.Field("encrypted")) ||
        !Unset(node.Field("has_drm")) || !Unset(node.Field("drm"));

    // Only a verified live room can request the player's source quality. The site decides
    // which quality to return. No query text or URL from the input can reach the request.
    public static Uri? Player(Uri page, ReadOnlySpan<byte> html)
    {
        Read(html, page, null, null, out string? room);
        return room == null ? null : new Uri("https://api.live.bilibili.com/xlive/web-room/v2/index/getRoomPlayInfo" +
            $"?room_id={room}&protocol=0,1&format=0,1,2&codec=0,1&qn=10000&platform=web");
    }

    internal static StreamInfo Read(ReadOnlySpan<byte> html, Uri page, byte[]? player = null, string? browserAgent = null) =>
        Read(html, page, player, Accounts.WebRooms.WebViewAgent(browserAgent), out _);

    private static bool Open(JsonElement data) =>
        data.Field("is_locked").ValueKind == JsonValueKind.False &&
        data.Field("is_hidden").ValueKind == JsonValueKind.False &&
        data.Field("encrypted").ValueKind == JsonValueKind.False && !Protected(data) &&
        !Protected(data.Field("playurl_info")) && !Protected(data.Field("playurl_info").Field("playurl"));

    private static StreamInfo Read(ReadOnlySpan<byte> html, Uri page, byte[]? player, string? browserAgent,
        out string? roomNumber)
    {
        roomNumber = null;
        if (html.Length > 2 * 1024 * 1024 || BilibiliLive.Number(page) is not { } id) return Missing;
        using var doc = BilibiliRoomPage.Parse(html);
        if (doc == null) return Missing;
        var root = doc.RootElement;
        var info = root.Field("roomInfoRes");
        var room = info.Field("data").Field("room_info");
        if (info.Number("code") != 0 || !BilibiliRoomPage.SameRoom(room, "room_id", id) &&
            !BilibiliRoomPage.SameRoom(room, "short_id", id)) return Missing;
        if (room.Number("lock_status") != 0 || room.Number("hidden_status") != 0 || Protected(room)) return Restricted;
        if (room.Number("live_status") is 0 or 2)
            return new(ProbeState.Upcoming, "哔哩哔哩直播间尚未开播，开播后可重新解析。");
        var init = root.Field("roomInitRes");
        var data = init.Field("data");
        if (init.Number("code") != 0 || !Open(data)) return Restricted;
        var number = room.Field("room_id").ToString();
        if (number.Length is 0 or > 20 || number[0] == '0' || number.AsSpan().ContainsAnyExceptInRange('0', '9') ||
            !BilibiliRoomPage.SameRoom(data, "room_id", number) || data.Number("live_status") != 1 ||
            room.Number("live_status") != 1 || room.Number("live_start_time") is not > 0 ||
            room.Number("live_start_time") != data.Number("live_time")) return Missing;
        var preview = BilibiliRoomPage.Describe(root, id, new(null, null, []));
        if (preview == null) return Missing;
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            number + "/" + room.Field("live_start_time").GetRawText())));
        var play = data.Field("playurl_info").Field("playurl");
        var available = ReadFormats(play, identity, page, browserAgent).ToList();
        if (player != null)
        {
            if (player.Length is 0 or > 1024 * 1024) return Missing;
            using var response = JsonDocument.Parse(player, new() { MaxDepth = 48, AllowDuplicateProperties = false });
            var result = response.RootElement;
            var current = result.Field("data");
            if (result.Number("code") != 0 || !Open(current)) return Restricted;
            if (!BilibiliRoomPage.SameRoom(current, "room_id", number) || current.Number("live_status") != 1 ||
                current.Number("live_time") != data.Number("live_time")) return Missing;
            var actual = ReadFormats(current.Field("playurl_info").Field("playurl"), identity, page, browserAgent).ToList();
            // An empty, protected or mismatched player response must never fall back to the initial page.
            if (actual.Count == 0) return Missing;
            available.InsertRange(0, actual);
        }
        roomNumber = number;
        var formats = available.OrderByDescending(f => f.Rank)
            .ThenByDescending(f => f.Codec == "H.264").ThenByDescending(f => f.Container == "HLS")
            .DistinctBy(f => f.Label).ToList();
        return formats.Count == 0 ? Missing : new(ProbeState.Live, "", Formats: formats) { Preview = preview };
    }

    private static IEnumerable<StreamFormat> ReadFormats(JsonElement play, string identity, Uri page,
        string? browserAgent)
    {
        foreach (var stream in Children(play.Field("stream")))
        foreach (var format in Children(stream.Field("format")))
        {
            var type = format.Text("format_name");
            bool hls = stream.Text("protocol_name") == "http_hls" && type is "ts" or "fmp4";
            if (!hls && (stream.Text("protocol_name") != "http_stream" || type != "flv")) continue;
            if (Protected(stream) || Protected(format)) continue;
            foreach (var item in Children(format.Field("codec")))
            {
                var keys = item.Field("drm_key_systems");
                if (Protected(item) || !Unset(keys) && !(keys.ValueKind == JsonValueKind.Array && keys.GetArrayLength() == 0) ||
                    item.Field("current_qn").ValueKind != JsonValueKind.Number ||
                    !item.Field("current_qn").TryGetInt32(out int qn) || qn is <= 0 or > 1000000 ||
                    Address(item, hls) is not { } address) continue;
                var codec = item.Text("codec_name") switch { "avc" => "H.264", "hevc" => "H.265", "av1" => "AV1", _ => "" };
                if (codec.Length == 0) continue;
                var media = item.Field("media_info");
                int? Size(string name) => media.Number(name) is double n and > 0 and <= 65536 ? (int)n : null;
                var quality = qn switch
                {
                    80 => "流畅", 150 => "高清", 250 => "超清", 400 => "蓝光", 10000 => "原画",
                    20000 => "4K", 30000 => "杜比", _ => $"档位 {qn}"
                };
                yield return new($"web-{qn}-{type}-{codec}", null, Size("width"), Size("height"), null, quality,
                    codec, hls ? "HLS" : "FLV", qn, 0)
                {
                    WebsiteBroadcast = identity,
                    VariantHint = Size("height") != null ? quality : "",
                    AudioCodec = item.Field("audio_codecs").Text("base")?.StartsWith("mp4a.", StringComparison.Ordinal) == true
                        ? "AAC" : "",
                    Sources = new(new MediaTrack(address, hls, browserAgent, null, null) { BilibiliPage = page }, null)
                };
            }
        }
    }

    private static Uri? Address(JsonElement item, bool hls)
    {
        var path = item.Text("base_url");
        if (path == null || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal)) return null;
        foreach (var entry in Children(item.Field("url_info")))
        {
            if (!LinkInput.TryCreate(entry.Text("host") ?? "", out var host) || !BilibiliLive.IsMediaHost(host.Address) ||
                host.Address.PathAndQuery != "/" || host.Address.Fragment.Length != 0) continue;
            var full = host.Address.GetLeftPart(UriPartial.Authority) + path + entry.Text("extra");
            if (LinkInput.TryCreate(full, out var link) && link.Host == host.Host && link.Address.Fragment.Length == 0 &&
                link.Address.AbsolutePath.EndsWith(hls ? ".m3u8" : ".flv", StringComparison.OrdinalIgnoreCase))
                return link.Address;
        }
        return null;
    }
}
