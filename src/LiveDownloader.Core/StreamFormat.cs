using System.Globalization;

namespace LiveDownloader.Core;

/// <summary>Holds format IDs for the next stage. Media URLs expire and are never persisted.</summary>
public sealed record StreamFormat(
    string VideoId, string? AudioId, int? Width, int? Height, double? Fps,
    string Quality, string Codec, string Container, double Rank, double Bitrate)
{
    public string Label
    {
        get
        {
            string size = Height is not null ? $"{Height}p" :
                Quality.Length > 0 ? Quality : "分辨率未知";
            string rate = Fps is double n ? $"{n.ToString("0.##", CultureInfo.InvariantCulture)} fps" : "帧率未知";
            return string.Join(" · ", new[] { size, rate, Codec, Container }.Where(s => s.Length > 0));
        }
    }

    public string Detail => string.Join("  ·  ", new[]
    {
        Width is > 0 && Height is > 0 ? $"{Width} × {Height}" : "分辨率未知",
        AudioId is null ? "" : "独立音轨",
        Bitrate > 0 ? $"约 {Bitrate:0} kbps" : ""
    }.Where(s => s.Length > 0));

    public static StreamFormat? Preferred(IReadOnlyList<StreamFormat> formats, int defaultHeight) =>
        formats.FirstOrDefault(f => f.Height == defaultHeight) ?? formats.FirstOrDefault();
}
