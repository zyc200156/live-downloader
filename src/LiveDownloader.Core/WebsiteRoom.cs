using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.Core;

internal static class WebsiteRoom
{
    // Unscoped responses, direct media, delegated pages and the two dedicated room
    // readers cannot opt into the general account preview.
    public static string? Identity(JsonElement root, Uri? address)
    {
        if (address == null || address.Scheme != "https" || !address.IsDefaultPort ||
            root.Text("extractor_key") is not { Length: > 0 and <= 100 } extractor ||
            extractor == "BiliLive" || root.Text("id") is not { Length: > 0 and <= 512 } id ||
            root.IsTrue("has_drm") || root.Text("has_drm") == "maybe") return null;
        var site = WebsiteDomains.Registrable(address.IdnHost);
        if (site is null or "bilibili.com" or "douyin.com") return null;
        if (root.Text("webpage_url") is { } page && (!LinkInput.TryCreate(page, out var source) ||
            source.Address.Scheme != "https" || !source.Address.IsDefaultPort ||
            WebsiteDomains.Registrable(source.Host) != site)) return null;
        if (extractor == "Generic" && (Channel(root) == null || root.Text("webpage_url") == null ||
            root.Text("title")?.StartsWith(id, StringComparison.Ordinal) == true)) return null;
        if (Path.GetExtension(address.AbsolutePath).ToLowerInvariant() is ".m3u8" or ".flv" or ".mpd" or ".ts" or ".mp4")
            return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{site}\n{extractor}\n{id}")));
    }

    private static string? Channel(JsonElement root) => Metadata.Display(root.Text("channel"), 60)
        ?? Metadata.Display(root.Text("uploader"), 60) ?? Metadata.Display(root.Text("creator"), 60);

    private static Uri? Cover(string? url)
    {
        if (url == null || !LinkInput.TryCreate(url, out var input)) return null;
        var image = input.Address;
        if (image.Scheme != "https" || !image.IsDefaultPort || image.IsLoopback ||
            image.HostNameType != UriHostNameType.Dns || image.Fragment.Length > 0 ||
            WebsiteDomains.Registrable(image.IdnHost) == null) return null;
        if (image.Query.Length == 0) return image;
        // YouTube supplies public poster paths with optional resize parameters.
        if (image.IdnHost == "i.ytimg.com" && (image.AbsolutePath.StartsWith("/vi/", StringComparison.Ordinal) ||
            image.AbsolutePath.StartsWith("/vi_webp/", StringComparison.Ordinal)))
            return new Uri(image.GetLeftPart(UriPartial.Path));
        return null;
    }

    public static RoomPreview Preview(JsonElement root)
    {
        var images = new List<Uri>(3);
        if (Cover(root.Text("thumbnail")) is { } main) images.Add(main);
        if (root.TryGetProperty("thumbnails", out var list) && list.ValueKind == JsonValueKind.Array)
            for (int i = list.GetArrayLength() - 1; i >= Math.Max(0, list.GetArrayLength() - 32) && images.Count < 3; i--)
                if (Cover(list[i].Text("url")) is { } image && !images.Contains(image)) images.Add(image);
        return new(Metadata.Display(root.Text("title"), 160), Channel(root), images);
    }

    // These labels may appear in history. Never copy arbitrary format notes from an account.
    public static string Quality(JsonElement format)
    {
        var tier = format.Text("format_note")?.Trim().ToLowerInvariant() switch
        {
            "source" or "original" or "原画" or "原画质" => "原画",
            "4k" or "uhd" => "4K", "hdr" => "HDR", "蓝光" => "蓝光",
            "超清" => "超清", "高清" => "高清", "标清" => "标清", "流畅" => "流畅",
            _ => ""
        };
        if (tier.Length == 0 && format.Number("height") is not (> 0 and <= 65536) &&
            format.Number("tbr") is double rate and >= 1 and <= 1000000)
            return $"{rate:0} kbps";
        return tier;
    }
}
