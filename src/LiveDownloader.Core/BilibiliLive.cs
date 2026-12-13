using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiveDownloader.Core;

/// <summary>Recognize only the numeric room handled by yt-dlp's BiliLive extractor.</summary>
internal static partial class BilibiliLive
{
    internal static string? Number(Uri address)
    {
        if (address.Scheme != "https" || address.IdnHost != "live.bilibili.com" ||
            !address.IsDefaultPort || address.UserInfo.Length != 0) return null;
        string path = address.AbsolutePath;
        const string alternate = "/blanc";
        if (path.StartsWith(alternate + "/", StringComparison.Ordinal)) path = path[alternate.Length..];
        if (path.EndsWith('/')) path = path[..^1];
        if (path.Length is < 2 or > 21 || path[0] != '/' || path[1] == '0' ||
            path.AsSpan(1).ContainsAnyExceptInRange('0', '9')) return null;
        return path[1..];
    }

    public static Uri? Page(Uri? address, JsonElement root) =>
        address != null && Number(address) is { } id && root.Text("extractor_key") == "BiliLive" &&
        root.Text("id") == id ? new Uri(address.GetLeftPart(UriPartial.Path)) : null;

    // Only fixed display names can reach history. Two or more mirrors of one rendition
    // should not erase the distinction between source and ultra_high_res.
    public static string Quality(JsonElement format)
    {
        string id = format.Text("format_id") ?? "";
        int suffix = id.LastIndexOf('-');
        if (suffix > 0 && suffix + 1 < id.Length && !id.AsSpan(suffix + 1).ContainsAnyExceptInRange('0', '9'))
            id = id[..suffix];
        return id switch
        {
            "low" => "流畅", "high_res" => "高清", "ultra_high_res" => "超清", "blue_ray" => "蓝光",
            "source" => "原画", "4K" => "4K", "dolby" => "杜比", _ => ""
        };
    }

    // Keep the parser's own standard agent for this rendition. Never relay arbitrary
    // strings, cookies, origins or signed page URLs from an authenticated JSON response.
    [GeneratedRegex(@"\AMozilla/5\.0 \(Windows NT 10\.0; Win64; x64\) AppleWebKit/537\.36 \(KHTML, like Gecko\) Chrome/[0-9]{2,3}\.0\.0\.0 Safari/537\.36\z")]
    private static partial Regex StandardAgent();
    public static string? ParserAgent(string? value) =>
        value is { Length: <= 160 } && StandardAgent().IsMatch(value) ? value : null;

    public static bool IsMediaHost(Uri address)
    {
        if (address.Scheme != "https" || !address.IsDefaultPort || address.UserInfo.Length != 0) return false;
        string host = address.IdnHost;
        return host.EndsWith(".bilivideo.com", StringComparison.Ordinal) ||
            host.EndsWith(".bilivideo.cn", StringComparison.Ordinal) ||
            host.EndsWith(".bilibili.com", StringComparison.Ordinal);
    }

    internal static Uri? Cover(string? value)
    {
        if (value == null || !LinkInput.TryCreate(value, out var link)) return null;
        var address = link.Address;
        if (address.Scheme != "https" || !address.IsDefaultPort || address.Query.Length > 0 ||
            address.Fragment.Length > 0 || address.IdnHost is not ("i0.hdslb.com" or "i1.hdslb.com" or "i2.hdslb.com") ||
            !address.AbsolutePath.StartsWith("/bfs/live/", StringComparison.Ordinal)) return null;
        return address;
    }

    public static RoomPreview Preview(JsonElement root)
    {
        var title = Metadata.Display(root.Text("title"), 160);
        var channel = Metadata.Display(root.Text("channel") ?? root.Text("uploader"), 60);
        var cover = Cover(root.Text("thumbnail"));
        return new(title, channel, cover == null ? [] : [cover]);
    }
}
