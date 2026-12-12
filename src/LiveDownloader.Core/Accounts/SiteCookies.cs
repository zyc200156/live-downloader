using System.Globalization;
using System.Text;

namespace LiveDownloader.Core.Accounts;

public enum AccountSite { Bilibili, YouTube, Sample }

/// <summary>Strict single-site Netscape files. Rebuild each row, never forward the source file.</summary>
internal sealed class SiteCookies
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
    public long? LastExpiry => _rows.Any(r => r.Expires == 0) ? null : _rows.Max(r => r.Expires);

    private SiteCookies(AccountSite site) => Site = site;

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
            _ => false
        };
    }

    public static SiteCookies Parse(AccountSite site, ReadOnlySpan<byte> data)
    {
        if (data.Length is 0 or > MaxBytes) throw Invalid();
        var result = new SiteCookies(site);
        var root = Domain(site);
        var seen = new HashSet<(string, string, string)>();
        string text;
        try { text = StrictUtf8.GetString(data); }
        catch (DecoderFallbackException) { throw Invalid(); }
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        if (reader.ReadLine()?.TrimEnd() is not (Header or "# HTTP Cookie File")) throw Invalid();

        while (reader.ReadLine() is { } raw)
        {
            if (raw.Length > 8192) throw Invalid();
            string line = raw;
            if (line.StartsWith("#HttpOnly_", StringComparison.Ordinal)) line = line[10..];
            else if (line.StartsWith('#') || string.IsNullOrWhiteSpace(line)) continue;

            string[] fields = line.Split('\t');
            if (fields.Length != 7 || fields[1] is not ("TRUE" or "FALSE") ||
                fields[3] is not ("TRUE" or "FALSE") || result._rows.Count >= 256) throw Invalid();
            bool children = fields[1] == "TRUE";
            string domain = fields[0].ToLowerInvariant();
            if (domain.StartsWith('.')) domain = domain[1..];
            if (domain.Length is 0 or > 253 || domain.Split('.').Any(part =>
                    part.Length is 0 or > 63 || part.StartsWith('-') || part.EndsWith('-') ||
                    !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) throw Invalid();
            if (domain != root && !domain.EndsWith("." + root, StringComparison.Ordinal))
                throw new InvalidDataException("文件含其他站点的数据。请选择仅包含当前平台的授权文件。");

            string path = fields[2], name = fields[5], value = fields[6];
            if (!long.TryParse(fields[4] == "" ? "0" : fields[4], NumberStyles.None,
                    CultureInfo.InvariantCulture, out long expiry) || expiry > 253402300799 ||
                !path.StartsWith('/') || path.Length > 1024 || path.Any(c => c is < '!' or > '~' or ';' or '\\' or '?' or '#') ||
                name.Length is 0 or > 256 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && !"!#$%&'*+-.^_`|~".Contains(c)) ||
                value.Length > 4096 || value.Any(c => c is < '!' or > '~' or ';' or ',' or '"' or '\\') ||
                !seen.Add((domain, path, name))) throw Invalid();
            if (site == AccountSite.Sample && (name != "LD_Test" || path != "/" || children ||
                domain != root || expiry == 0 || !Guid.TryParseExact(value, "N", out _))) throw Invalid();
            if (name.StartsWith("__Host-", StringComparison.Ordinal) && (children || path != "/")) throw Invalid();
            if (value.Length != 0) result._rows.Add(new(domain, children, path, expiry, name, value));
        }

        if (result._rows.Count == 0) throw Invalid();
        return result;

        static InvalidDataException Invalid() => new("请使用有效的 UTF-8 Netscape 格式站点授权文件（最多 256 KiB）。");
    }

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
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pairs = _rows.Where(r => r.Live(now) && r.Applies(request)).OrderByDescending(r => r.Path.Length)
            .Select(r => r.Key + "=" + r.Value);
        var text = string.Join("; ", pairs);
        return text.Length == 0 ? null : text;
    }
}
