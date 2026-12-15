using System.Text.RegularExpressions;
using LiveDownloader.Core.Douyin;

namespace LiveDownloader.Core.Accounts;

/// <summary>Build a fixed first-party page. Never navigate to arbitrary paths, share parameters
/// or fragments from a signed-in task. The same rules are used by the editor and the browser.</summary>
public static partial class WebRooms
{
    public static Uri? Canonical(AccountSite site, Uri address)
    {
        if (!address.IsAbsoluteUri || address.Scheme != "https" || !address.IsDefaultPort ||
            address.UserInfo.Length != 0) return null;
        string path = address.AbsolutePath;
        if (path.EndsWith('/')) path = path[..^1];
        return site switch
        {
            AccountSite.Bilibili when BilibiliLive.Number(address) is { } id => new($"https://live.bilibili.com/{id}"),
            AccountSite.Douyin when DouyinLink.Number(address) is { } id && id[0] != '0' => new($"https://live.douyin.com/{id}"),
            AccountSite.KuaishouWeb when address.IdnHost == "live.kuaishou.com" && path.StartsWith("/u/", StringComparison.Ordinal) &&
                Name(path[3..]) => new($"https://live.kuaishou.com{path}"),
            AccountSite.HuyaWeb when address.IdnHost == "www.huya.com" && DigitalRoom(path) =>
                new($"https://www.huya.com{path}"),
            AccountSite.DouyuWeb when address.IdnHost == "www.douyu.com" && DigitalRoom(path) =>
                new($"https://www.douyu.com{path}"),
            AccountSite.TwitCastingWeb when address.IdnHost is "twitcasting.tv" or "www.twitcasting.tv" &&
                path.Length > 1 && TwitCastingName(path[1..]) => new($"https://twitcasting.tv{path}"),
            _ => null
        };
    }

    private static bool DigitalRoom(string path) => path.Length is >= 2 and <= 13 &&
        path[0] == '/' && path[1] != '0' && !path.AsSpan(1).ContainsAnyExceptInRange('0', '9');

    private static bool Name(string id) => id.Length is > 0 and <= 64 &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    private static bool TwitCastingName(string id) =>
        Name(id.StartsWith("c:", StringComparison.Ordinal) || id.StartsWith("g:", StringComparison.Ordinal) ? id[2..] : id)
        && id.ToLowerInvariant() is not ("login" or "logout" or "settings" or "search" or "help" or "index" or "shop" or "category");

    internal static bool MediaHost(AccountSite site, Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length > 0 ||
            uri.Fragment.Length > 0 || uri.HostNameType != UriHostNameType.Dns) return false;
        bool Under(string root) => uri.IdnHost == root || uri.IdnHost.EndsWith("." + root, StringComparison.Ordinal);
        return site switch
        {
            AccountSite.Bilibili => BilibiliLive.IsMediaHost(uri),
            AccountSite.Douyin => DouyinLink.MediaHost(uri),
            AccountSite.KuaishouWeb => Under("yximgs.com") || Under("kwaicdn.com"),
            AccountSite.TwitCastingWeb => Under("twitcasting.tv"),
            AccountSite.HuyaWeb => Under("flv.huya.com") && FlvPath(uri),
            AccountSite.DouyuWeb => (Under("douyucdn.cn") || Under("douyucdn2.cn")) &&
                uri.AbsolutePath.StartsWith("/live/", StringComparison.Ordinal) && FlvPath(uri),
            _ => false
        };
    }

    private static bool FlvPath(Uri uri)
    {
        var name = uri.Segments.Last();
        return name.Length is > 4 and <= 180 && name.EndsWith(".flv", StringComparison.OrdinalIgnoreCase) &&
            name[..^4].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    }

    // Only the actual WebView2 runtime's standard desktop identifier is allowed. Do not
    // forward site-provided strings, custom browser flags or extra product identifiers.
    [GeneratedRegex(@"\AMozilla/5\.0 \(Windows NT 10\.0; Win64; x64\) AppleWebKit/537\.36 \(KHTML, like Gecko\) Chrome/[0-9]{2,3}\.0\.0\.0 Safari/537\.36 Edg/[0-9]{2,3}\.[0-9]{1,4}\.[0-9]{1,5}\.[0-9]{1,5}\z")]
    private static partial Regex EdgeAgent();
    internal static string? WebViewAgent(string? value) =>
        value is { Length: <= 160 } && EdgeAgent().IsMatch(value) ? value : null;

    public static bool ChannelMedia(AccountSite site, Uri uri) =>
        site is AccountSite.HuyaWeb or AccountSite.DouyuWeb && MediaHost(site, uri);
}
