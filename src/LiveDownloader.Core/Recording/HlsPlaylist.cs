using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LiveDownloader.Core.Recording;

internal sealed record MediaPart(Uri Address, long? Offset = null, long? Length = null)
{
    // Signed query parameters can be refreshed between successive playlist requests.
    public string Identity => $"{Address.GetLeftPart(UriPartial.Path)}|{Offset}|{Length}";

    public override string ToString() => "media part";
}

internal sealed record HlsSegment(long Number, MediaPart Data, MediaPart? Init,
    double Duration, DateTimeOffset? Time, bool Gap, bool Discontinuity);

/// <summary>Only complete, unencrypted media segments are consumed. Never follow an alternate rendition.</summary>
internal sealed class HlsPlaylist
{
    public IReadOnlyList<HlsSegment> Segments { get; }
    public double TargetSeconds { get; }
    public bool Ended { get; }
    public string? BeginningId { get; }

    private HlsPlaylist(List<HlsSegment> segments, double target, bool ended, bool appendOnly)
    {
        Segments = segments;
        TargetSeconds = target;
        Ended = ended;
        if (appendOnly && !ended && segments is [{ Number: 0, Gap: false } first, ..])
        {
            // A sliding playlist can also start at zero. EVENT and a stable opening segment are both required.
            string identity = FormattableString.Invariant(
                $"{first.Data.Identity}|{first.Init?.Identity}|{first.Time?.UtcTicks}|{first.Duration:R}");
            BeginningId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        }
    }

    private static readonly Regex Attribute = new(
        "(?:^|,)([A-Z0-9-]+)=(?:\"([^\"]*)\"|([^,]+))", RegexOptions.NonBacktracking);

    public static HlsPlaylist Parse(Uri source, string body)
    {
        using var reader = new StringReader(body);
        if (reader.ReadLine()?.TrimStart('\ufeff').Trim() != "#EXTM3U") throw Invalid();
        var segments = new List<HlsSegment>();
        long number = 0;
        double target = 6;
        double duration = 0;
        bool ended = false, appendOnly = false, gap = false, discontinuity = false;
        DateTimeOffset? time = null;
        MediaPart? init = null;
        string? byteRange = null;
        string? raw;
        while ((raw = reader.ReadLine()) != null)
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            int colon = line.IndexOf(':');
            string tag = colon < 0 ? line : line[..colon];
            string value = colon < 0 ? "" : line[(colon + 1)..];
            switch (tag)
            {
                case "#EXT-X-STREAM-INF":
                    throw new RecordingException("该地址仍是多画质总清单，请重新解析并选择具体格式。");
                case "#EXT-X-MEDIA-SEQUENCE":
                    if (segments.Count != 0 || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number)
                        || number > long.MaxValue - 1000000) throw Invalid();
                    break;
                case "#EXT-X-PLAYLIST-TYPE": appendOnly = value == "EVENT"; break;
                case "#EXT-X-TARGETDURATION": target = Seconds(value); break;
                case "#EXTINF": duration = Seconds(value.Split(',')[0]); break;
                case "#EXT-X-ENDLIST": ended = true; break;
                case "#EXT-X-GAP": gap = true; break;
                case "#EXT-X-DISCONTINUITY": discontinuity = true; break;
                case "#EXT-X-SKIP": throw new RecordingException("站点只返回增量清单，无法确认直播连续性。");
                case "#EXT-X-KEY":
                case "#EXT-X-SESSION-KEY":
                    if (GetAttribute(value, "METHOD") != "NONE")
                        throw new RecordingException("此直播流已加密，当前版本不支持录制。");
                    break;
                case "#EXT-X-BYTERANGE": byteRange = value; break;
                case "#EXT-X-MAP":
                    init = Part(source, GetAttribute(value, "URI") ?? throw Invalid(),
                        GetAttribute(value, "BYTERANGE"), init);
                    break;
                case "#EXT-X-PROGRAM-DATE-TIME":
                    time = DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var date) ? date : null;
                    break;
                default:
                    if (line.StartsWith('#')) break;
                    if (duration <= 0 || segments.Count > 100000) throw Invalid();
                    var part = Part(source, line, byteRange, segments.LastOrDefault()?.Data);
                    segments.Add(new(number++, part, init, duration, time, gap, discontinuity));
                    if (time?.Year < 9999) time = time.Value.AddSeconds(duration);
                    duration = 0;
                    gap = discontinuity = false;
                    byteRange = null;
                    break;
            }
        }

        if (segments.Count == 0) throw new RecordingException("暂未取得完整的直播分片，请稍后重试。");
        return new(segments, target, ended, appendOnly);
    }

    private static MediaPart Part(Uri source, string relative, string? range, MediaPart? previous)
    {
        if (string.IsNullOrWhiteSpace(relative) || !Uri.TryCreate(source, relative, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0) throw Invalid();
        if (range == null) return new(uri);

        string[] pieces = range.Split('@');
        if (pieces.Length > 2 || !long.TryParse(pieces[0], NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            || size <= 0) throw Invalid();
        long offset;
        if (pieces.Length == 2)
        {
            if (!long.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out offset)) throw Invalid();
        }
        else if (previous is { Offset: { } start, Length: { } length } && previous.Address == uri)
            offset = start + length;
        else throw Invalid();

        if (offset < 0 || offset > long.MaxValue - size) throw Invalid();
        return new(uri, offset, size);
    }

    private static double Seconds(string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ||
            !double.IsFinite(n) || n is <= 0 or > 86400) throw Invalid();
        return n;
    }

    private static string? GetAttribute(string text, string key)
    {
        foreach (Match match in Attribute.Matches(text))
            if (match.Groups[1].Value == key)
                return match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
        return null;
    }

    private static RecordingException Invalid() => new("直播清单格式无效，无法安全选择录制起点。");
}
