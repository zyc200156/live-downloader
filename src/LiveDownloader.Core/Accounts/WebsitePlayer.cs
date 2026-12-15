using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core.Accounts;

/// <summary>Read the narrow, site-specific projection returned by the script-disabled room.
/// Only a matched, live, unlocked broadcast may contribute formats or a card preview.</summary>
internal static partial class WebsitePlayer
{
    private static readonly StreamInfo Missing = new(ProbeState.NoFormats,
        "网站未返回本场直播的可用画质，请核对完整直播间链接和访问权限。");
    private static readonly StreamInfo Denied = new(ProbeState.LoginRequired,
        "直播间需要其他权限或受到保护，无法使用本次网页会话。");
    private static readonly StreamInfo Offline = new(ProbeState.Upcoming, "当前没有直播，开播后可重新解析。");

    private static JsonDocument Parse(byte[] data) => JsonDocument.Parse(data,
        new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });

    private static JsonElement Field(this JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) ? value : default;

    private static bool SameId(JsonElement data, string id) =>
        data.ValueKind is JsonValueKind.String or JsonValueKind.Number && data.ToString() == id;

    private static Uri? Media(AccountSite site, string? address) =>
        address != null && LinkInput.TryCreate(address, out var link) && WebRooms.MediaHost(site, link.Address)
            ? link.Address : null;

    private static string Broadcast(Uri address, string id) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address.AbsoluteUri + "/" + id)));

    private static StreamInfo Display(AccountSite site, JsonElement room, List<StreamFormat> formats)
    {
        if (formats.Count == 0) return Missing;
        var cover = Media(site, room.Text("cover"));
        if (cover != null && site == AccountSite.TwitCastingWeb &&
            !cover.IdnHost.StartsWith("imagegw", StringComparison.Ordinal)) cover = null;
        var preview = new RoomPreview(Metadata.Display(room.Text("title"), 160),
            Metadata.Display(room.Text("channel"), 60), cover == null ? [] : [cover]);
        return new(ProbeState.Live, "", Formats: formats.OrderByDescending(f => f.Rank)
            .ThenByDescending(f => f.Bitrate).DistinctBy(f => f.Label).ToList()) { Preview = preview };
    }

    internal static StreamInfo Kuaishou(Uri address, byte[] bytes)
    {
        const AccountSite site = AccountSite.KuaishouWeb;
        if (WebRooms.Canonical(site, address) != address || bytes.Length is 0 or > 1024 * 1024) return Missing;
        using var doc = Parse(bytes);
        var room = doc.RootElement;
        if (room.IsTrue("limited")) return new(ProbeState.Failed, "快手限制了访问频率。请稍后手动重新解析。");
        if (room.Field("blocked").ValueKind != JsonValueKind.False) return Denied;
        var owner = address.AbsolutePath[3..];
        if (!SameId(room.Field("owner"), owner) && !SameId(room.Field("alias"), owner)) return Missing;
        if (room.Field("live").ValueKind == JsonValueKind.False) return Offline;
        if (!room.IsTrue("live") || room.Text("id") is not { Length: > 0 and <= 96 } id ||
            !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ||
            room.Field("formats") is not { ValueKind: JsonValueKind.Array } options ||
            options.GetArrayLength() > 64) return Missing;
        string identity = Broadcast(address, id);
        List<StreamFormat> formats = [];
        foreach (var option in options.EnumerateArray())
        {
            if (option.Field("blocked").ValueKind != JsonValueKind.False ||
                Media(site, option.Text("url")) is not { } media ||
                !media.AbsolutePath.EndsWith(".flv", StringComparison.OrdinalIgnoreCase)) continue;
            var (quality, rank) = option.Text("quality") switch
            {
                "ORIGINAL" or "ORIGIN" => ("原画", 6),
                "BLUE_RAY" or "BLUERAY" => ("蓝光", 5),
                "SUPER" => ("蓝光", 4),
                "HIGH" => ("超清", 3),
                "STANDARD" => ("高清", 2),
                "LOW" or "SMOOTH" => ("流畅", 1),
                _ => ("", 0)
            };
            if (rank == 0) continue;
            int? Size(string key) => option.Number(key) is double n and > 0 and <= 65536 ? (int)n : null;
            double rate = option.Number("bitrate") is double kbps and > 0 and <= 500000 ? kbps : 0;
            formats.Add(new($"web-ks-{rank}", null, Size("width"), Size("height"), null, quality, "", "FLV", rank, rate)
            {
                WebsiteBroadcast = identity,
                VariantHint = Size("height") != null ? quality : "",
                Sources = new(new MediaTrack(media, false, null, null, null), null)
            });
        }
        return Display(site, room, formats);
    }

    internal static StreamInfo TwitCasting(Uri address, byte[] bytes, byte[]? player)
    {
        const AccountSite site = AccountSite.TwitCastingWeb;
        if (WebRooms.Canonical(site, address) != address || bytes.Length is 0 or > 32768) return Missing;
        using var doc = Parse(bytes);
        var room = doc.RootElement;
        if (room.Field("blocked").ValueKind != JsonValueKind.False) return Denied;
        if (!string.Equals(room.Text("owner"), address.AbsolutePath[1..], StringComparison.OrdinalIgnoreCase))
            return Missing;
        if (room.Field("live").ValueKind == JsonValueKind.False) return Offline;
        if (!room.IsTrue("live") || room.Text("id") is not { Length: > 0 and <= 20 } id || id[0] == '0' ||
            id.AsSpan().ContainsAnyExceptInRange('0', '9') || player is not { Length: > 0 and <= 65536 }) return Missing;
        using var response = Parse(player);
        var stream = response.RootElement;
        if (stream.Field("blocked").ValueKind != JsonValueKind.False) return Denied;
        if (!SameId(stream.Field("id"), id) || !stream.IsTrue("live")) return Missing;
        string identity = Broadcast(address, id);
        List<StreamFormat> formats = [];
        foreach (var (key, quality, rank) in new[] { ("high", "高", 3), ("medium", "中", 2), ("low", "低", 1) })
        {
            if (Media(site, stream.Field("streams").Text(key)) is not { } media ||
                !media.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) continue;
            formats.Add(new($"web-tc-{key}", null, null, null, null, quality + "画质", "", "HLS", rank, 0)
            {
                WebsiteBroadcast = identity,
                Sources = new(new MediaTrack(media, true, null, null, null), null)
            });
        }
        return Display(site, room, formats);
    }
}
