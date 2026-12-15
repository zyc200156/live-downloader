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
    internal string SiteKey { get; }
    public bool Remembered => Revision != null;
    public bool Direct { get; }
    public bool IsWeb { get; }
    internal long LastUse { get; set; } = Environment.TickCount64;
    public bool IsSample => Site == AccountSite.Sample;
    public bool Revoked => Volatile.Read(ref _data) is null or { Web.Closed: true };
    public bool Expired => _expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public const string SignInAgain = "网页登录已失效，请在账号管理中重新登录，再为任务选择账号。";
    public WebSignIn WebSignIn => Volatile.Read(ref _data)?.Web?.SignIn ?? WebSignIn.Unconfirmed;
    public bool Available => !Revoked && !Expired && WebSignIn != WebSignIn.SignedOut;
    public DateTimeOffset? Expires => _expiry is { } e ? DateTimeOffset.FromUnixTimeSeconds(e) : null;
    public string Number => Id.ToString("N")[..6].ToUpperInvariant();

    internal SiteAccount(AccountStore owner, Guid id, SiteCookies jar, byte[]? revision)
    {
        Owner = owner;
        Id = id;
        _data = jar;
        _expiry = jar.LastExpiry;
        Site = jar.Site;
        SiteKey = jar.SiteKey;
        Direct = jar.Direct;
        IsWeb = jar.Web != null;
        Revision = revision;
    }

    public bool Accepts(Uri address) => SiteCookies.ValidEntry(Site, address, SiteKey) &&
        (!Direct || address.IdnHost == "live.bilibili.com") &&
        (!IsWeb || WebRooms.Canonical(Site, address) != null);
    internal SiteCookies? Read()
    {
        if (!Available) return null;
        if (Remembered && !Owner.IsCurrent(this))
        {
            Revoke();
            return null;
        }
        return Volatile.Read(ref _data);
    }
    internal void Revoke() => Interlocked.Exchange(ref _data, null)?.Web?.Dispose();

    public override string ToString() => WebsiteDomains.Label(SiteKey);
}
