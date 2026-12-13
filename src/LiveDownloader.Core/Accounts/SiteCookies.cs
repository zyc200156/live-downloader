using System.Globalization;
using System.Text;

namespace LiveDownloader.Core.Accounts;

// Numeric values are persisted in the encrypted account file.
public enum AccountSite { Bilibili = 0, YouTube = 1, Sample = 2, Douyin = 3 }

/// <summary>Rebuild every row and apply the same site, scope and lifetime checks to all formats.</summary>
internal sealed partial class SiteCookies
{
    internal const int MaxBytes = 256 * 1024;
    private const string Header = "# Netscape HTTP Cookie File";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly List<Row> _rows = [];
    private sealed class Row(string domain, bool children, string path, long expiry, string key, string value)
    {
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
    public long? LastExpiry => _rows.Any(r => r.Expires == 0) ? null : _rows.Max(r => r.Expires);

    private SiteCookies(AccountSite site) => Site = site;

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
        _ => throw new InvalidDataException()
    };

    public static bool ValidEntry(AccountSite site, Uri uri)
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
            _ => false
        };
    }

    // Saved accounts always use our canonical Netscape format. Only imports may infer a real site.
    public static SiteCookies Parse(AccountSite site, ReadOnlySpan<byte> data) =>
        ParseRows(NetscapeRows(Decode(data)), site);

    internal static SiteCookies Detect(ReadOnlySpan<byte> data)
    {
        string text = Decode(data);
        var first = text.AsSpan().TrimStart();
        return ParseRows(first is ['[', ..] or ['{', ..] ? JsonRows(text) : NetscapeRows(text), null);
    }

    private static string Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length is 0 or > MaxBytes) throw Invalid();
        try { return StrictUtf8.GetString(data).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw Invalid(); }
    }

    private static IEnumerable<Row> NetscapeRows(string text)
    {
        using var reader = new StringReader(text);
        if (reader.ReadLine()?.TrimEnd() is not (Header or "# HTTP Cookie File")) throw Invalid();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 8192) throw Invalid();
            if (line.StartsWith("#HttpOnly_", StringComparison.Ordinal)) line = line[10..];
            else if (line.StartsWith('#') || string.IsNullOrWhiteSpace(line)) continue;

            string[] fields = line.Split('\t');
            if (fields.Length != 7 || fields[1] is not ("TRUE" or "FALSE") ||
                fields[3] is not ("TRUE" or "FALSE") ||
                !long.TryParse(fields[4] == "" ? "0" : fields[4], NumberStyles.None,
                    CultureInfo.InvariantCulture, out long expiry)) throw Invalid();
            yield return new(fields[0], fields[1] == "TRUE", fields[2], expiry, fields[5], fields[6]);
        }
    }

    private static SiteCookies ParseRows(IEnumerable<Row> rows, AccountSite? site)
    {
        SiteCookies? result = null;
        var seen = new HashSet<(string, string, string)>();
        foreach (var row in rows)
        {
            string domain = row.Domain.ToLowerInvariant();
            if (domain.StartsWith('.')) domain = domain[1..];
            if (domain.Length is 0 or > 253 || domain.Split('.').Any(part =>
                    part.Length is 0 or > 63 || part.StartsWith('-') || part.EndsWith('-') ||
                    !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) throw Invalid();

            bool Matches(AccountSite candidate) => domain == Domain(candidate) ||
                domain.EndsWith("." + Domain(candidate), StringComparison.Ordinal);
            if (site == null)
            {
                if (Matches(AccountSite.Bilibili)) site = AccountSite.Bilibili;
                else if (Matches(AccountSite.YouTube)) site = AccountSite.YouTube;
                else if (Matches(AccountSite.Douyin)) site = AccountSite.Douyin;
                else throw new InvalidDataException("仅支持哔哩哔哩、抖音或 YouTube 的单站点授权。");
            }
            if (!Matches(site.Value))
                throw new InvalidDataException("包含其他站点的数据。请只导入同一平台的授权。");

            string path = row.Path, name = row.Key, value = row.Value;
            if (row.Expires is < 0 or > 253402300799 || seen.Count >= 256 ||
                !path.StartsWith('/') || path.Length > 1024 || path.Any(c => c is < '!' or > '~' or ';' or '\\' or '?' or '#') ||
                name.Length is 0 or > 256 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && !"!#$%&'*+-.^_`|~".Contains(c)) ||
                value.Length > 4096 || value.Any(c => c is < '!' or > '~' or ';' or ',' or '"' or '\\') ||
                !seen.Add((domain, path, name))) throw Invalid();
            if (site == AccountSite.Sample && (name != "LD_Test" || path != "/" || row.Children ||
                domain != Domain(site.Value) || row.Expires == 0 || !Guid.TryParseExact(value, "N", out _))) throw Invalid();
            if (name.StartsWith("__Host-", StringComparison.Ordinal) && (row.Children || path != "/")) throw Invalid();
            if (value.Length == 0) continue;
            result ??= new SiteCookies(site.Value);
            result._rows.Add(new(domain, row.Children, path, row.Expires, name, value));
        }
        return result ?? throw Invalid();
    }

    private static InvalidDataException Invalid() => new("无法识别授权。请使用单站点的 Netscape TXT 或 Cookie JSON，UTF-8，最多 256 KiB。");

    // Always narrow real credentials to HTTPS, even when the imported record was not marked Secure.
    public byte[] Export(bool includeExpired)
    {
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
        if (!ValidEntry(Site, original) || request.UserInfo.Length != 0) return null;
        if (Site == AccountSite.Sample)
        {
            if (request.Scheme != original.Scheme || request.Authority != original.Authority ||
                !request.AbsolutePath.StartsWith("/" + original.Segments[1], StringComparison.Ordinal)) return null;
        }
        else if (request.Scheme != "https" || !request.IsDefaultPort) return null;
        if (Site == AccountSite.Douyin && (Douyin.DouyinLink.Number(request) == null ||
            Douyin.DouyinLink.Number(request) != Douyin.DouyinLink.Number(original))) return null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pairs = _rows.Where(r => r.Live(now) && r.Applies(request)).OrderByDescending(r => r.Path.Length)
            .Select(r => r.Key + "=" + r.Value);
        var text = string.Join("; ", pairs);
        return text.Length == 0 ? null : text;
    }
}
