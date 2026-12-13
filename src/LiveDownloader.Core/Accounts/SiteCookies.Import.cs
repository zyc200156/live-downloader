using System.Globalization;

namespace LiveDownloader.Core.Accounts;

internal sealed partial class SiteCookies
{
    private const int MaxRows = 256;

    internal static SiteCookies Detect(ReadOnlySpan<byte> data, out AccountFileReview review)
    {
        string text = Decode(data);
        bool json = text.AsSpan().TrimStart() is ['[', ..] or ['{', ..];
        review = new(json);
        return ParseRows(json ? JsonRows(text) : NetscapeRows(text), null, review);
    }

    // Only fixed explanations and physical line numbers may leave the parser.
    private static InvalidDataException Problem(int line, string code, string reason) =>
        line > 0 ? new($"TXT-{code} · 第 {line} 行{reason}") : Invalid();

    private static IEnumerable<Row> NetscapeRows(string text)
    {
        using var reader = new StringReader(text);
        int number = 0;
        bool header = false;
        while (reader.ReadLine() is { } line)
        {
            number++;
            if (line.Length > 8192)
                throw Problem(number, "02", "过长。请核对是否为每行一条的 Netscape TXT。");
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!header)
            {
                if (line.Trim().TrimStart('\uFEFF') is not (Header or "# HTTP Cookie File"))
                    throw Problem(number, "01", "缺少 Netscape 文件头。Header 无站点，无法导入。");
                header = true;
                continue;
            }
            if (line.StartsWith("#HttpOnly_", StringComparison.Ordinal)) line = line[10..];
            else if (line.StartsWith('#')) continue;

            if (line.Any(c => c != '\t' && char.IsControl(c)))
                throw Problem(number, "10", "包含不安全的控制符。请重新选择文件。");
            string[] fields = line.Split('\t');
            if (fields.Length != 7)
                throw Problem(number, "03", "应有 7 列，以制表符分隔。请使用未排版的原始文件。");
            if (fields[1] is not ("TRUE" or "FALSE") || fields[3] is not ("TRUE" or "FALSE"))
                throw Problem(number, "04", "的站点范围或安全标记无效。");
            if (!TryExpiry(fields[4], out long expiry))
                throw Problem(number, "05", "的到期时间无效。需要 Unix 秒数。");
            yield return new(fields[0], fields[1] == "TRUE", fields[2], expiry, fields[5], fields[6], number);
        }
        if (!header) throw new InvalidDataException("TXT-01 · 未找到 Netscape 文件头。请确认文件格式和编码。");
    }

    private static bool TryExpiry(string field, out long expiry)
    {
        expiry = 0;
        if (field.Length == 0) return true;
        if (long.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out expiry))
            return expiry <= 253402300799;
        int dot = field.IndexOf('.');
        if (dot <= 0 || !long.TryParse(field.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out expiry) ||
            expiry > 253402300799 || dot == field.Length - 1) return false;
        // Truncate without rounding a timestamp up or converting a fractional epoch to a session.
        var fraction = field.AsSpan(dot + 1);
        if (fraction.ContainsAnyExceptInRange('0', '9')) return false;
        if (fraction.ContainsAnyExcept('0'))
        {
            if (expiry == 253402300799) return false;
            expiry = Math.Max(1, expiry);
        }
        return true;
    }

    private static AccountSite CheckSite(string domain, AccountSite? expected, int line)
    {
        if (domain.Length is 0 or > 253 || domain.Split('.').Any(part =>
                part.Length is 0 or > 63 || part.StartsWith('-') || part.EndsWith('-') ||
                !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
            throw Problem(line, "06", "的站点格式无效。");
        bool Matches(AccountSite site) => domain == Domain(site) ||
            domain.EndsWith("." + Domain(site), StringComparison.Ordinal);

        if (expected != null)
        {
            if (Matches(expected.Value)) return expected.Value;
            const string mixed = "包含其他站点的数据。请只导入同一平台的授权。";
            throw line == 0 ? new InvalidDataException(mixed) : Problem(line, "07", mixed);
        }
        if (Matches(AccountSite.Bilibili)) return AccountSite.Bilibili;
        if (Matches(AccountSite.YouTube)) return AccountSite.YouTube;
        if (Matches(AccountSite.Douyin)) return AccountSite.Douyin;
        const string unsupported = "仅支持哔哩哔哩、抖音或 YouTube 的单站点授权。";
        throw line == 0 ? new InvalidDataException(unsupported) : Problem(line, "06", "站点不受支持。" + unsupported);
    }

    private static SiteCookies ParseRows(IEnumerable<Row> rows, AccountSite? site, AccountFileReview? review = null)
    {
        SiteCookies? result = null;
        var seen = new Dictionary<(string, string, string), Row>();
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int count = 0;
        foreach (var row in rows)
        {
            if (++count > MaxRows) throw Problem(row.Line, "08", "超过 256 条上限。请精简授权。");
            string domain = row.Domain.ToLowerInvariant();
            if (domain.StartsWith('.')) domain = domain[1..];
            // Validate EVERY row, even expired, blank or incompatible entries. Never choose a site
            // by ignoring other domains. No recovery path widens a host or path.
            site = CheckSite(domain, site, row.Line);
            string path = row.Path, name = row.Key, value = row.Value;
            if (row.Expires is < 0 or > 253402300799 || !path.StartsWith('/') || path.Length > 1024 ||
                path.Any(c => c is < '!' or > '~' or ';' or '\\' or '?' or '#') ||
                name.Length is 0 or > 256 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && !"!#$%&'*+-.^_`|~".Contains(c)) ||
                name.StartsWith("__Host-", StringComparison.Ordinal) && (row.Children || path != "/"))
                throw Problem(row.Line, "09", "的路径、名称或作用域无效。");
            if (value.Length > 4096 || value.Any(c => char.IsControl(c) || c == ';'))
                throw Problem(row.Line, "10", "含不安全的分隔符、控制符或超长字段。请重新选择文件。");
            if (site == AccountSite.Sample && (name != "LD_Test" || path != "/" || row.Children ||
                domain != Domain(site.Value) || row.Expires == 0 || !Guid.TryParseExact(value, "N", out _))) throw Invalid();

            bool inactive = value.Length == 0 || !row.Live(now);
            if (review is { IsJson: false } && inactive)
            {
                review.Inactive++;
                continue;
            }

            if (!seen.TryAdd((domain, path, name), row))
            {
                var previous = seen[(domain, path, name)];
                if (review is not { IsJson: false } || previous.Children != row.Children ||
                    previous.Expires != row.Expires || previous.Value != value)
                    throw Problem(row.Line, "11", "与已有记录冲突。请只保留同一站点、同一账号的单份授权。");
                review.Repeated++;
                continue;
            }

            if (value.Any(c => c is < '!' or > '~' or ',' or '"' or '\\'))
            {
                // Do not write unsupported text to an HTTP header, alter it or silently accept
                // a partial import. Persisted files and JSON continue to use strict validation.
                if (review is not { IsJson: false }) throw Invalid();
                review.Incompatible++;
                review.FirstIncompatibleLine ??= row.Line;
                continue;
            }
            if (review is { IsJson: true } && inactive)
            {
                review.Inactive++;
                continue;
            }
            if (value.Length == 0) continue;
            result ??= new SiteCookies(site.Value);
            result._rows.Add(new(domain, row.Children, path, row.Expires, name, value));
        }
        if (result == null)
        {
            if (review?.FirstIncompatibleLine is int first)
                throw Problem(first, "12", "含不兼容字符，文件中没有其他可用记录。");
            if (review?.Inactive > 0) throw new InvalidDataException("FILE-04 · 授权已过期或为空，请重新选择。");
            if (review is { IsJson: false }) throw new InvalidDataException("TXT-13 · 文件中没有授权记录。");
            throw Invalid();
        }
        if (review != null) review.Accepted = result._rows.Count;
        return result;
    }
}
