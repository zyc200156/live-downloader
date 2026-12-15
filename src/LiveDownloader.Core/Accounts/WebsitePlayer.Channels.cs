using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core.Accounts;

internal static partial class WebsitePlayer
{
    // The room must be public, active and playing a single clear stream in its own player.
    // Never synthesize a different quality, session field, address or URL parameter.
    internal static StreamInfo Channel(AccountSite site, Uri address, byte[] bytes, byte[]? player, string? browserAgent)
    {
        if (site is not (AccountSite.HuyaWeb or AccountSite.DouyuWeb) || WebRooms.Canonical(site, address) != address ||
            bytes.Length is 0 or > 32768) return Missing;
        using var doc = Parse(bytes);
        var room = doc.RootElement;
        string number = address.AbsolutePath[1..];
        if (!SameId(room.Field("room"), number)) return Missing;
        if (room.Field("blocked").ValueKind != JsonValueKind.False) return Denied;
        if (room.Field("live").ValueKind == JsonValueKind.False) return Offline;
        if (!room.IsTrue("live") || room.Text("id") is not { Length: > 0 and <= 24 } id ||
            id[0] == '0' || !id.All(char.IsAsciiDigit) || room.Number("start") is not (>= 1 and <= 9999999999) ||
            player is not { Length: > 0 and <= LinkInput.MaxLength } ||
            Media(site, Encoding.UTF8.GetString(player)) is not { } media) return Missing;

        // The site chooses the actual stream. Expiring query strings and CDN hosts may change,
        // but a different broadcast, room or rendition cannot replace the selected one.
        var identity = Broadcast(address, id + "/" + room.Field("start").GetRawText() + "/" + media.AbsolutePath);
        var cover = ChannelCover(site, room.Text("cover"));
        var title = Metadata.Display(room.Text("title"), 160);
        var channel = Metadata.Display(room.Text("channel"), 60);
        if (title == null || channel == null) return Missing;
        int? Size(string name) => room.Number(name) is double n and > 0 and <= 65536 ? (int)n : null;
        var track = new MediaTrack(media, false, WebRooms.WebViewAgent(browserAgent), null, null);
        var format = new StreamFormat("web-current-flv", null, Size("width"), Size("height"), null,
            "网页当前画质", "", "FLV", 1, 0)
        {
            WebsiteBroadcast = identity,
            VariantHint = Size("height") != null ? "网页当前画质" : "",
            Sources = new(track, null)
        };
        return new(ProbeState.Live, "", Formats: [format])
            { Preview = new RoomPreview(title, channel, cover == null ? [] : [cover]) };
    }

    private static Uri? ChannelCover(AccountSite site, string? source)
    {
        if (source == null || !LinkInput.TryCreate(source, out var link)) return null;
        var image = link.Address;
        if (image.Scheme != "https" || image.UserInfo.Length != 0 || !image.IsDefaultPort ||
            image.Query.Length > 0 || image.Fragment.Length > 0) return null;
        return site switch
        {
            AccountSite.HuyaWeb when image.IdnHost == "anchorpost.msstatic.com" => image,
            AccountSite.DouyuWeb when image.IdnHost is "rpic.douyucdn.cn" or "rpic.douyucdn2.cn" => image,
            _ => null
        };
    }
}
