using System.Globalization;

namespace LiveDownloader.Core;

/// <summary>Media endpoints remain in memory only. Always re-resolve before recording.</summary>
public sealed record StreamFormat(
    string VideoId, string? AudioId, int? Width, int? Height, double? Fps,
    string Quality, string Codec, string Container, double Rank, double Bitrate)
{
    internal Recording.MediaPair? Sources { get; init; }
    internal string? WebsiteBroadcast { get; init; }
    internal bool HasBroadcastId { get; init; }
    internal string AudioCodec { get; init; } = "";
    internal string VariantHint { get; init; } = "";

    // A failed refresh may keep the chosen identity, never its expiring transport address.
    public StreamFormat WithoutSources() => this with { Sources = null };

    public bool Matches(StreamFormat other) =>
        WebsiteBroadcast == other.WebsiteBroadcast && VideoId == other.VideoId && AudioId == other.AudioId &&
        Height == other.Height && Width == other.Width && Fps == other.Fps &&
        Codec == other.Codec && AudioCodec == other.AudioCodec && Container == other.Container && Quality == other.Quality;

    public override string ToString() => Label;

    // Quality labels and batch matching use the same precision. Keep raw FPS for stream identity.
    public double? DisplayFps => Fps is { } rate ? Math.Round(rate, 2, MidpointRounding.AwayFromZero) : null;

    public string Label
    {
        get
        {
            string size = Width is > 0 && Height > Width ? $"{Width} × {Height}" :
                Height is not null ? $"{Height}p" :
                Quality.Length > 0 ? Quality : "分辨率未知";
            string rate = DisplayFps is double n ? $"{n.ToString("0.##", CultureInfo.InvariantCulture)} fps" : "帧率未知";
            // Keep the distinguishing fields visible even in a narrow quality picker.
            string[] parts = VariantHint.Length > 0 ? [size, Container, VariantHint, rate, Codec] : [size, rate, Codec, Container];
            return string.Join(" · ", parts.Where(s => s.Length > 0));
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
