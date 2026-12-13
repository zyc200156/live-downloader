namespace LiveDownloader.Core.Accounts;

/// <summary>Opaque selection shared by parsing and recording. No secret is a public property.</summary>
public sealed class SiteAccount
{
    private SiteCookies? _data;
    private readonly long? _expiry;
    internal AccountStore Owner { get; }
    internal Guid Id { get; }
    internal byte[]? Revision { get; }
    public AccountSite Site { get; }
    public bool Remembered => Revision != null;
    public bool Direct { get; }
    internal long LastUse { get; set; } = Environment.TickCount64;
    public bool IsSample => Site == AccountSite.Sample;
    public bool Revoked => Volatile.Read(ref _data) == null;
    public bool Expired => _expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public bool Available => !Revoked && !Expired;
    public DateTimeOffset? Expires => _expiry is { } e ? DateTimeOffset.FromUnixTimeSeconds(e) : null;
    public string Number => Id.ToString("N")[..6].ToUpperInvariant();

    internal SiteAccount(AccountStore owner, Guid id, SiteCookies jar, byte[]? revision)
    {
        Owner = owner;
        Id = id;
        _data = jar;
        _expiry = jar.LastExpiry;
        Site = jar.Site;
        Direct = jar.Direct;
        Revision = revision;
    }

    public bool Accepts(Uri address) => SiteCookies.ValidEntry(Site, address) &&
        (!Direct || address.IdnHost == "live.bilibili.com");
    internal SiteCookies? Read()
    {
        if (Expired || Revoked) return null;
        if (Remembered && !Owner.IsCurrent(this))
        {
            Revoke();
            return null;
        }
        return Volatile.Read(ref _data);
    }
    internal void Revoke() => Interlocked.Exchange(ref _data, null);

    public override string ToString() => Site switch
    {
        AccountSite.Bilibili => "哔哩哔哩",
        AccountSite.YouTube => "YouTube",
        AccountSite.Douyin => "抖音",
        _ => "本机测试"
    };
}
