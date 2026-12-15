namespace LiveDownloader.Core.Accounts;

/// <summary>A suggestion contains only a known website. No paths, room identifiers, filenames or credentials.</summary>
public sealed record LoginTarget
{
    private LoginTarget(string domain, AccountSite? web) => (Domain, Web) = (domain, web);
    public static LoginTarget YouTube { get; } = new("youtube.com", null);
    // Public names only. This list describes supported entry points, never a login inventory.
    public static IReadOnlyList<LoginTarget> Common { get; } = Array.AsReadOnly<LoginTarget>(
    [
        new("bilibili.com", AccountSite.Bilibili), new("douyin.com", AccountSite.Douyin),
        new("huya.com", AccountSite.HuyaWeb), new("douyu.com", AccountSite.DouyuWeb),
        new("kuaishou.com", AccountSite.KuaishouWeb), new("twitcasting.tv", AccountSite.TwitCastingWeb),
        YouTube, new("twitch.tv", null), new("kick.com", null), new("tiktok.com", null), new("nicovideo.jp", null)
    ]);
    public string Domain { get; }
    public AccountSite? Web { get; }
    public string Label => WebsiteDomains.Label(Domain);
    public bool Accepts(AccountImport value) => value.Data.SiteKey == Domain;
    public override string ToString() => Label;

    public static IReadOnlyList<LoginTarget> Suggest(IEnumerable<Uri?> addresses)
    {
        var targets = new Dictionary<string, LoginTarget>(StringComparer.Ordinal);
        foreach (var address in addresses)
        {
            if (address is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0,
                    HostNameType: UriHostNameType.Dns } || WebsiteDomains.Registrable(address.IdnHost) is not { } domain ||
                WebsiteDomains.KnownLabel(domain) == null) continue;
            var site = Common.FirstOrDefault(item => item.Domain == domain)?.Web ??
                (domain == YouTube.Domain ? AccountSite.YouTube : AccountSite.Website);
            if (!SiteCookies.ValidEntry(site, address, domain)) continue;
            if (!targets.TryGetValue(domain, out var existing) || existing.Web == null)
                targets[domain] = new(domain, WebRooms.Canonical(site, address) == null ? null : site);
        }
        return targets.Values.ToArray();
    }
}
