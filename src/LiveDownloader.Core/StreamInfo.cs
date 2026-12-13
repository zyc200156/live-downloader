using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core;

public enum ProbeState
{
    Queued, Running, Live, Upcoming, Ended, NotLive, Unknown, LoginRequired, NoFormats,
    Duplicate, Invalid, Failed, TimedOut, Cancelled, ToolUnavailable
}

public sealed record StreamInfo(
    ProbeState State, string Message, string? Title = null, string? Channel = null,
    Uri? Thumbnail = null, IReadOnlyList<StreamFormat>? Formats = null)
{
    // Signed cover URLs and titles from an authorized room belong only on the current task.
    [System.Text.Json.Serialization.JsonIgnore]
    public RoomPreview? Preview { get; internal init; }

    public static readonly StreamInfo Cancelled = new(ProbeState.Cancelled, "已取消解析，可随时重试。");
    public static readonly StreamInfo Timeout = new(ProbeState.TimedOut, "解析超时，请检查网络后重试。");
    public static readonly StreamInfo ToolMissing = new(ProbeState.ToolUnavailable,
        "解析组件缺失、损坏或不可用，请完整解压官方验证包。");
    public static readonly StreamInfo Failed = new(ProbeState.Failed, "暂时无法解析，请检查链接和网络后重试。");
    public static readonly StreamInfo Invalid = new(ProbeState.Invalid,
        "请填写完整的 HTTP 或 HTTPS 链接，不能包含账号、密码或空格。");
}

// Deliberately not a record. StreamInfo.ToString() must not print the fields of a preview.
public sealed class RoomPreview
{
    internal RoomPreview(string? title, string? channel, IReadOnlyList<Uri> covers) =>
        (Title, Channel, Covers) = (title, channel, covers);

    public string? Title { get; }
    public string? Channel { get; }
    public IReadOnlyList<Uri> Covers { get; }
}

public interface IStreamProbe
{
    Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken cancellation);
    Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken cancellation, LogChannel log) =>
        InspectAsync(input, cancellation);
    Task<StreamInfo> InspectCardAsync(LinkInput input, CancellationToken cancellation, LogChannel log) =>
        InspectAsync(input, cancellation, log);
}
