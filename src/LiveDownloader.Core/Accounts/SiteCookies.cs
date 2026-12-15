using System.Globalization;
using System.Text;

namespace LiveDownloader.Core.Accounts;

// Values 0–4 are persisted in the encrypted account file. Web-only modes never reach disk.
// Existing authorization files for these sites still use Website with their original domain.
public enum AccountSite
{
    Bilibili = 0, YouTube = 1, Sample = 2, Douyin = 3, Website = 4, KuaishouWeb = 5, TwitCastingWeb = 6,
    HuyaWeb = 7, DouyuWeb = 8
}

/// <summary>Rebuild every row and apply the same site, scope and lifetime checks to all formats.</summary>
internal sealed partial class SiteCookies
{
    internal const int MaxBytes = 256 * 1024;
    private const string Header = "# Netscape HTTP Cookie File";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly List<Row> _rows = [];
    private sealed class Row(string domain, bool children, string path, long expiry, string key, string value, int line = 0)
    {
        public int Line { get; } = line;
        public string Domain { get; } = domain;
        public bool Children { get; } = children;
        public string Path { get; } = path;
        public long Expires { get; } = expiry;
        public string Key { get; } = key;
        public string Value { get; } = value;
        public bool Live(long now) => Expires == 0 || Expires > now;
        public bool Applies(Uri uri) =>
            (uri.IdnHost.Equals(Domain, StringComparison.OrdinalIgnoreCase) ||
                Children && uri.IdnHost.EndsWith("." + Domain, StringComparison.OrdinalIgnoreCase)) &&
            (uri.AbsolutePath.Equals(Path, StringComparison.Ordinal) ||
                uri.AbsolutePath.StartsWith(Path.EndsWith('/') ? Path : Path + "/", StringComparison.Ordinal));
    }

    public AccountSite Site { get; }
    internal bool Direct { get; private set; }
    internal IWebRoomSession? Web { get; private init; }
    public long? LastExpiry => Web != null || _rows.Any(r => r.Expires == 0) ? null : _rows.Max(r => r.Expires);

    internal string SiteKey { get; }

    private SiteCookies(AccountSite site, string? key = null)
    {
        Site = site;
        SiteKey = key ?? Domain(site);
    }

    internal static SiteCookies Browser(IWebRoomSession session) =>
        !session.Closed && (session.Site == AccountSite.Douyin ||
            session.Site is AccountSite.Bilibili or AccountSite.KuaishouWeb or AccountSite.TwitCastingWeb or
                AccountSite.HuyaWeb or AccountSite.DouyuWeb &&
            session.SignIn == WebSignIn.Confirmed)
            ? new(session.Site) { Web = session } : throw new InvalidOperationException("网页会话不可用。");

    // A value supplied by the user for live playback. Never widen the scope to all of bilibili.com.
    internal static SiteCookies BilibiliSession(string text)
    {
        const string prefix = "SESSDATA=";
        if (text.StartsWith(prefix, StringComparison.Ordinal)) text = text[prefix.Length..];
        if (text.Length is < 16 or > 4096 || text.StartsWith(prefix, StringComparison.Ordinal) ||
            text.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._~%+/*=".Contains(c)) ||
            text.TrimEnd('=').Contains('='))
            throw new InvalidDataException("请只填本人授权的 SESSDATA 单个值，勿填密码、整段 Cookie 或多行内容。");

        var jar = ParseRows([
            new("live.bilibili.com", false, "/", 0, "SESSDATA", text),
            new("api.live.bilibili.com", false, "/", 0, "SESSDATA", text)
        ], AccountSite.Bilibili);
        jar.Direct = true;
        return jar;
    }

    public static SiteCookies Sample(DateTimeOffset end)
    {
        var jar = new SiteCookies(AccountSite.Sample);
        jar._rows.Add(new("127.0.0.1", false, "/", end.ToUnixTimeSeconds(), "LD_Test", Guid.NewGuid().ToString("N")));
        return jar;
    }

    internal string SampleValue => Site == AccountSite.Sample ? _rows.Single().Value : throw new InvalidOperationException();

    private static string Domain(AccountSite site) => site switch
    {
        AccountSite.Bilibili => "bilibili.com",
        AccountSite.YouTube => "youtube.com",
        AccountSite.Douyin => "douyin.com",
        AccountSite.Sample => "127.0.0.1",
        AccountSite.KuaishouWeb => "kuaishou.com",
        AccountSite.TwitCastingWeb => "twitcasting.tv",
        AccountSite.HuyaWeb => "huya.com",
        AccountSite.DouyuWeb => "douyu.com",
        _ => throw new InvalidDataException()
    };

    public static bool ValidEntry(AccountSite site, Uri uri, string? siteKey = null)
    {
        if (!uri.IsAbsoluteUri || uri.UserInfo.Length != 0) return false;
        if (site == AccountSite.Sample)
            return uri.Scheme == "http" && uri.IdnHost == "127.0.0.1" && uri.Port > 0 &&
                uri.Segments.Length == 3 && Guid.TryParseExact(uri.Segments[1].TrimEnd('/'), "N", out _) &&
                uri.Segments[2] == "sample.m3u8" && string.IsNullOrEmpty(uri.Query);

        return uri.Scheme == "https" && uri.IsDefaultPort && site switch
        {
            AccountSite.Bilibili => uri.IdnHost is "live.bilibili.com" or "www.bilibili.com" or "bilibili.com",
            AccountSite.YouTube => uri.IdnHost is "youtube.com" or "www.youtube.com" or "m.youtube.com",
            AccountSite.Douyin => Douyin.DouyinLink.Number(uri) != null,
            AccountSite.KuaishouWeb or AccountSite.TwitCastingWeb or AccountSite.HuyaWeb or AccountSite.DouyuWeb =>
                WebRooms.Canonical(site, uri) != null,
            AccountSite.Website => siteKey != null && WebsiteDomains.Registrable(uri.IdnHost) == siteKey,
            _ => false
        };
    }

    // Saved accounts always use our canonical Netscape format. Only imports may infer a real site.
    public static SiteCookies Parse(AccountSite site, ReadOnlySpan<byte> data) =>
        ParseRows(NetscapeRows(Decode(data)), site);

    private static string Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length is 0 or > MaxBytes) throw Invalid();
        try { return StrictUtf8.GetString(data).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw new InvalidDataException("FILE-02 · 文件编码不符合要求，请使用 UTF-8。"); }
    }

    private static InvalidDataException Invalid() => new("无法识别授权。请使用单站点的 Netscape TXT 或 Cookie JSON，UTF-8，最多 256 KiB。");

    // Always narrow real credentials to HTTPS, even when the imported record was not marked Secure.
    public byte[] Export(bool includeExpired)
    {
        if (Web != null) throw new InvalidOperationException("网页会话仅在站点窗口内使用。");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var output = new StringBuilder(Header).Append('\n');
        foreach (var row in _rows.Where(r => includeExpired || r.Live(now)))
        {
            output.Append(row.Children ? "." : "").Append(row.Domain).Append('\t')
                .Append(row.Children ? "TRUE" : "FALSE").Append('\t').Append(row.Path)
                .Append(Site == AccountSite.Sample ? "\tFALSE\t" : "\tTRUE\t")
                .Append(row.Expires.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(row.Key).Append('\t').Append(row.Value).Append('\n');
        }
        return StrictUtf8.GetBytes(output.ToString());
    }

    public string? ForRequest(Uri original, Uri request)
    {
        if (Web != null || !ValidEntry(Site, original, SiteKey) || !request.IsAbsoluteUri || request.UserInfo.Length != 0) return null;
        if (Site == AccountSite.Sample)
        {
            if (request.Scheme != original.Scheme || request.Authority != original.Authority ||
                !request.AbsolutePath.StartsWith("/" + original.Segments[1], StringComparison.Ordinal)) return null;
        }
        else if (request.Scheme != "https" || !request.IsDefaultPort) return null;
        if (Site == AccountSite.Website && WebsiteDomains.Registrable(request.IdnHost) != SiteKey) return null;
        if (Site == AccountSite.Douyin && (Douyin.DouyinLink.Number(request) == null ||
            Douyin.DouyinLink.Number(request) != Douyin.DouyinLink.Number(original))) return null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pairs = _rows.Where(r => r.Live(now) && r.Applies(request)).OrderByDescending(r => r.Path.Length)
            .Select(r => r.Key + "=" + r.Value);
        var text = string.Join("; ", pairs);
        return text.Length == 0 ? null : text;
    }
}
