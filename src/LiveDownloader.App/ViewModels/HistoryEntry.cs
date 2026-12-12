using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

public sealed record HistoryEntry(RecordingResult Result)
{
    public string Title => Result.Title;
    public string Status => Result.Status;
    public bool Incomplete => Result.Outcome == RecordingOutcome.Interrupted;
    public bool Stopped => Result.Outcome == RecordingOutcome.Stopped;
    public bool CanRecover => Result.Recoverable;
    public bool HasFile => Result.FilePath != null;
    public string Location => Result.FilePath ?? "未生成文件";
    public string Date => Result.Started.ToLocalTime().ToString("yyyy-MM-dd  HH:mm");
    public string Container => Path.GetExtension(Result.FilePath)?.TrimStart('.').ToUpperInvariant() ?? "";
    public string Duration => Result.Duration > TimeSpan.Zero ? Clock(Result.Duration) : "时长未知";
    public string Details => string.Join("    ·    ", new[] { Date, Duration, Result.Quality, Container,
        Size(Result.Bytes) }.Where(x => x.Length > 0));

    internal static string Clock(TimeSpan span) => $"{(long)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
    internal static string Size(long bytes) => bytes switch
    {
        >= 1073741824 => $"{bytes / 1073741824d:0.00} GB",
        >= 1048576 => $"{bytes / 1048576d:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0} KB",
        _ => $"{bytes} B"
    };
}
