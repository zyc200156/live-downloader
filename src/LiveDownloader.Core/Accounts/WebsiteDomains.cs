using System.Collections.Frozen;
using System.Globalization;

namespace LiveDownloader.Core.Accounts;

/// <summary>Find the registrable domain without sending an account domain to an online service.</summary>
internal static class WebsiteDomains
{
    private static readonly IdnMapping Idn = new() { UseStd3AsciiRules = true };
    private static readonly FrozenSet<string> Rules = ReadRules();

    // Include the PRIVATE section so unrelated tenants of sites like github.io stay separate.
    private static FrozenSet<string> ReadRules()
    {
        using var input = typeof(WebsiteDomains).Assembly.GetManifestResourceStream("public_suffix_list.dat")
            ?? throw new InvalidDataException("缺少站点后缀表。");
        using var reader = new StreamReader(input);
        var rules = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            int start = line.StartsWith('!') ? 1 : line.StartsWith("*.", StringComparison.Ordinal) ? 2 : 0;
            rules.Add(line[..start] + Idn.GetAscii(line[start..]).ToLowerInvariant());
        }
        return rules.ToFrozenSet(StringComparer.Ordinal);
    }

    public static string? Normalize(string value)
    {
        if (value.Length is 0 or > 253 || value.EndsWith('.') || value.Any(c =>
                c <= 127 && !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.'))) return null;
        try
        {
            var ascii = Idn.GetAscii(value).ToLowerInvariant();
            if (ascii.Length > 253 || ascii.EndsWith('.') || !ascii.Contains('.') ||
                Idn.GetAscii(Idn.GetUnicode(ascii)).ToLowerInvariant() != ascii) return null;
            return ascii;
        }
        catch (ArgumentException) { return null; }
    }

    // Longest match, including wildcard rules and their exceptions. Refuse unknown TLDs
    // instead of assuming that the final label of an intranet address is a public suffix.
    public static string? Registrable(string domain)
    {
        int previous = -1;
        for (int start = 0; start < domain.Length;)
        {
            var candidate = domain[start..];
            if (Rules.Contains("!" + candidate)) return candidate;
            var dot = domain.IndexOf('.', start);
            if (Rules.Contains(candidate) || dot >= 0 && Rules.Contains("*" + domain[dot..]))
                return previous < 0 ? null : domain[previous..];
            if (dot < 0) break;
            previous = start;
            start = dot + 1;
        }
        return null;
    }

    public static string Label(string domain) => KnownLabel(domain) ?? domain;

    internal static string? KnownLabel(string domain) => domain switch
    {
        "bilibili.com" => "哔哩哔哩",
        "douyin.com" => "抖音",
        "youtube.com" => "YouTube",
        "127.0.0.1" => "本机测试",
        "twitch.tv" => "Twitch · twitch.tv",
        "tiktok.com" => "TikTok · tiktok.com",
        "douyu.com" => "斗鱼 · douyu.com",
        "huya.com" => "虎牙 · huya.com",
        "kuaishou.com" => "快手 · kuaishou.com",
        "twitcasting.tv" => "TwitCasting",
        "nicovideo.jp" => "Niconico · nicovideo.jp",
        "weibo.com" => "微博 · weibo.com",
        "kick.com" => "Kick · kick.com",
        _ => null
    };
}
