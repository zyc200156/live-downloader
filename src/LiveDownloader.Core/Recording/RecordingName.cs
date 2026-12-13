using System.Globalization;

namespace LiveDownloader.Core.Recording;

/// <summary>The preview and final move use the same timestamp and suffix, even after a long preflight.</summary>
public sealed class RecordingName
{
    internal Guid Id { get; } = Guid.NewGuid();
    internal DateTimeOffset Time { get; } = DateTimeOffset.Now;

    public string Preview(string title, RecordingContainer container) =>
        Format(Time, title, Id, container == RecordingContainer.Mp4 ? ".mp4" : ".mkv");

    internal static string Format(DateTimeOffset time, string title, Guid id, string extension) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{time:yyyyMMdd-HHmmss}_{SafeTitle(title) ?? "Live"}_{id.ToString("N")[..8]}{extension}");

    // Only a vetted display title may be opted in. Never derive one from a URL, account or stream id.
    public static string? RoomTitle(string? title)
    {
        if (Metadata.Display(title, 160) is not { } text) return null;
        foreach (string field in new[] { "sessdata=", "sessionid=", "authorization=", "cookie=", "password=" })
            if (text.Contains(field, StringComparison.OrdinalIgnoreCase)) return null;
        return SafeTitle(text) == null ? null : text;
    }

    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    private static string? SafeTitle(string title)
    {
        var clean = new string(title.Where(c => !char.IsControl(c) && !Invalid.Contains(c))
            .Take(48).ToArray()).Trim().TrimEnd('.');
        if (clean.Length > 0 && char.IsHighSurrogate(clean[^1])) clean = clean[..^1];
        return string.IsNullOrWhiteSpace(clean) ? null : clean;
    }
}
