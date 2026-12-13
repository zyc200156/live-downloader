using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

public enum StartPoint { Current, Beginning }
public enum RecordingContainer { Mkv, Mp4 }
public enum RecordingOutcome { Completed, Stopped, Interrupted, Recovered }
public enum RecordingPhase { Checking, Connecting, Recording, Reconnecting, Finalizing }

/// <summary>Immutable snapshot of what the user confirmed, including the destination.</summary>
public sealed record RecordingRequest(
    LinkInput Input, string Title, StreamFormat Format, string DirectoryPath,
    RecordingContainer Container, StartPoint Start, TimeSpan? Limit, string? BeginningId = null)
{
    public RecordingName? Name { get; init; }
    public LogChannel Log { get; init; }
    public bool RetryOnDisconnect { get; init; } = true;
    internal Action<RecordingResult>? Checkpoint { get; init; }
    public static readonly TimeSpan MaxDuration = new(99, 59, 59);
}

public sealed record RecordingOptions(bool CanStart, string? BeginningId, bool CanUseMp4, string Explanation)
{
    public bool CanRewind => CanStart && BeginningId != null;
    public static RecordingOptions Unavailable(string reason) => new(false, null, false, reason);
}

public sealed record RecordingProgress(RecordingPhase Phase, TimeSpan Elapsed, long Bytes, int RetryAttempt = 0);

public sealed record RecordingResult(
    Guid Id, DateTimeOffset Started, string Title, string Quality, string? FilePath,
    RecordingOutcome Outcome, TimeSpan Duration, long Bytes, string Message)
{
    // Absent in old journals, whose filenames always used Started.
    public DateTimeOffset? NameTime { get; init; }
    public bool ReachedEnd { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Status => Outcome switch
    {
        RecordingOutcome.Completed => "已完成",
        RecordingOutcome.Stopped => "已手动停止",
        RecordingOutcome.Recovered => "已恢复",
        _ => "已中断"
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Playable => FilePath != null && Outcome != RecordingOutcome.Interrupted;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Recoverable => Outcome == RecordingOutcome.Interrupted && FilePath != null &&
        HistoryStore.IsMediaPath(FilePath) && Path.GetFileName(FilePath).Equals(
            $"Live-{Id:N}.part{Path.GetExtension(FilePath)}", StringComparison.OrdinalIgnoreCase);
}

public interface IRecorder
{
    Task<RecordingOptions> CheckAsync(LinkInput input, StreamFormat format, CancellationToken cancellation);
    Task<RecordingOptions> CheckAsync(LinkInput input, StreamFormat format, CancellationToken cancellation, LogChannel log) =>
        CheckAsync(input, format, cancellation);
    Task<RecordingResult> RecordAsync(RecordingRequest request, IProgress<RecordingProgress> progress,
        CancellationToken stop);
}

// Exceptions crossing into the UI are created only with fixed, sanitized messages.
internal sealed class RecordingException(string message) : Exception(message)
{
    internal bool ExpiredPlaylist { get; init; }
}

internal sealed class MediaTrack(Uri address, bool hls, string? userAgent, string? referrer, string? origin)
{
    public Uri Address { get; } = address;
    public bool IsHls { get; } = hls;
    public string? UserAgent { get; } = userAgent;
    public string? Referrer { get; } = referrer;
    public string? Origin { get; } = origin;
    internal Uri? BilibiliPage { get; init; }

    public override string ToString() => IsHls ? "HLS" : "HTTP";
}

internal sealed record MediaPair(MediaTrack Video, MediaTrack? Audio);
internal sealed record ResolvedStream(StreamFormat Format, MediaPair Media, HlsPlaylist? Video, HlsPlaylist? Audio);
