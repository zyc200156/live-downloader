using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

public enum TaskGroup { All, Busy, Ready, Attention }

public sealed class TaskCard(int number) : NotifyBase
{
    private StreamInfo _info = new(ProbeState.Queued, "等待解析…");
    private StreamFormat? _selected;
    private int _preferredHeight;
    private RecordingProgress? _progress;
    private RecordingRequest? _recording;
    private bool _stopping;
    private string? _correction;
    public int Number { get; } = number;
    public string NumberText => $"#{Number:00}";
    internal LinkInput? Input { get; private set; }
    internal string? TestKey { get; set; }
    internal CancellationTokenSource? Operation { get; set; }
    internal Task Completion { get; set; } = Task.CompletedTask;
    internal string? EditValue => Input?.Address.OriginalString ?? _correction;
    public string Host => Input?.Host ?? "输入有误";
    private bool IsTest => TestKey != null && Input?.Key == TestKey;
    public string Source => IsTest ? "本机测试流   ·   共 90 秒" :
        string.IsNullOrEmpty(_info.Channel) ? Host : $"{Host}   ·   {_info.Channel}";
    public string Title => IsTest ? "测试直播 · 时间码与提示音" : _info.Title ?? State switch
    {
        ProbeState.Queued => "等待解析",
        ProbeState.Running => "正在读取直播间",
        ProbeState.Invalid => $"请检查第 {Number} 条链接",
        ProbeState.Duplicate => "该链接已在任务列表中",
        ProbeState.Live => "直播流",
        ProbeState.Unknown => "媒体流",
        ProbeState.NotLive => "点播视频",
        ProbeState.Upcoming => "等待开播",
        ProbeState.Ended => "直播已结束",
        _ => $"直播任务 {NumberText}"
    };
    public Uri? Thumbnail => _info.Thumbnail;
    public string Message => _info.Message;
    public ProbeState State => _info.State;
    public bool IsBusy => State is ProbeState.Queued or ProbeState.Running;
    public bool CanRetry => !IsRecording && !IsBusy && Input != null;
    public bool ShowRetry => CanRetry && !CanRecord;
    public bool IsRecording => _recording != null;
    public bool Editable => !IsRecording;
    public bool CanRecord => !IsRecording && State == ProbeState.Live && Input != null && _selected != null;
    public bool CanStop => IsRecording && !_stopping && _progress?.Phase != RecordingPhase.Finalizing;
    public bool ShowFormats => HasFormats && !IsRecording;
    public string? Destination => _recording?.DirectoryPath;
    public string RecordingLabel => _recording is { } r ? $"{r.Format.Label}  ·  {r.Container.ToString().ToUpperInvariant()}" : "";
    public string ProgressLabel => _progress is { } p
        ? $"{HistoryEntry.Clock(p.Elapsed)}  /  {(_recording?.Limit is { } limit ? HistoryEntry.Clock(limit) : "录到下播")}     ·     {HistoryEntry.Size(p.Bytes)}"
        : "";
    public bool HasLimit => _recording?.Limit != null;
    public double Percent => _recording?.Limit is { } total && _progress != null
        ? Math.Min(100, 100 * _progress.Elapsed.TotalSeconds / total.TotalSeconds) : 0;
    public bool HasFormats => _info.Formats is { Count: > 0 };
    public IReadOnlyList<StreamFormat> Formats => _info.Formats ?? [];
    public TaskGroup Group => IsBusy ? TaskGroup.Busy : State == ProbeState.Live ? TaskGroup.Ready : TaskGroup.Attention;

    public StreamFormat? Selected
    {
        get => _selected;
        set
        {
            if (!IsRecording && value is not null && Set(ref _selected, value))
            {
                Notify(nameof(FormatHint));
                Notify(nameof(FormatDetail));
            }
        }
    }

    public string FormatHint => _preferredHeight > 0 && HasFormats && Formats.All(f => f.Height != _preferredHeight)
        ? $"无 {_preferredHeight}p，已回退" : $"{Formats.Count} 种格式";
    public string FormatDetail => _selected?.Detail ?? "";
    public string RetryText => HasFormats ? "重新解析" : "重试";
    public string Status => IsRecording ? RecordingStatus : State switch
    {
        ProbeState.Queued => "等待中", ProbeState.Running => "解析中", ProbeState.Live => "直播中",
        ProbeState.Upcoming => "未开播", ProbeState.Ended => "已下播", ProbeState.NotLive => "非直播",
        ProbeState.LoginRequired => "需要登录", ProbeState.NoFormats => "无可用格式",
        ProbeState.Unknown => "状态未知", ProbeState.Invalid => "链接有误",
        ProbeState.Duplicate => "重复链接", ProbeState.TimedOut => "解析超时",
        ProbeState.Cancelled => "已取消", ProbeState.ToolUnavailable => "组件异常",
        _ => "解析失败"
    };

    private string RecordingStatus => _stopping ? "停止中" : _progress?.Phase switch
    {
        RecordingPhase.Checking => "复核中",
        RecordingPhase.Connecting => "连接中",
        RecordingPhase.Finalizing => "校验中",
        _ => "录制中"
    };

    internal void SetRecording(RecordingRequest? request)
    {
        _recording = request;
        _stopping = false;
        _progress = request == null ? null : new(RecordingPhase.Checking, TimeSpan.Zero, 0);
        Notify(string.Empty);
    }

    internal void UpdateProgress(RecordingProgress value)
    {
        _progress = value;
        Notify(nameof(Status));
        Notify(nameof(CanStop));
        Notify(nameof(ProgressLabel));
        Notify(nameof(Percent));
    }

    internal void MarkStopping()
    {
        _stopping = true;
        Notify(nameof(Status));
        Notify(nameof(CanStop));
    }

    internal void MarkEnded() => Apply(_info with
    {
        State = ProbeState.Ended, Message = "直播流已结束，录制结果可在历史中查看。", Formats = null
    });

    internal void Reset(LinkInput? input, string original, int preferredHeight)
    {
        Input = input;
        // Preserve simple typos for editing. Do not keep invalid credentials or query strings.
        _correction = input is null && original.Length <= 512 &&
            original.All(c => char.IsLetterOrDigit(c) || c is '.' or '/' or ':' or '-' or '_')
            ? original : null;
        _preferredHeight = preferredHeight;
        Apply(new(ProbeState.Queued, "等待其他链接解析完成…"));
    }

    internal void Apply(StreamInfo info)
    {
        _info = info;
        _selected = StreamFormat.Preferred(Formats, _preferredHeight);
        Notify(string.Empty);
    }
}
