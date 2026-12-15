using LiveDownloader.Core.Douyin;

namespace LiveDownloader.Core.Accounts;

/// <summary>Build a fixed first-party page. Never navigate to arbitrary paths, share parameters
/// or fragments from a signed-in task. The same rules are used by the editor and the browser.</summary>
public static class WebRooms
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
            AccountSite.TwitCastingWeb when address.IdnHost is "twitcasting.tv" or "www.twitcasting.tv" &&
                path.Length > 1 && TwitCastingName(path[1..]) => new($"https://twitcasting.tv{path}"),
            _ => null
        };
    }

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
            _ => false
        };
    }
}
