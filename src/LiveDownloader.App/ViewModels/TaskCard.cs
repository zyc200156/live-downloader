using LiveDownloader.Core;

namespace LiveDownloader.App.ViewModels;

public enum TaskGroup { All, Busy, Ready, Attention }

public sealed class TaskCard(int number) : NotifyBase
{
    private StreamInfo _info = new(ProbeState.Queued, "等待解析…");
    private StreamFormat? _selected;
    private int _preferredHeight;
    private string? _correction;
    public int Number { get; } = number;
    public string NumberText => $"#{Number:00}";
    internal LinkInput? Input { get; private set; }
    internal CancellationTokenSource? Operation { get; set; }
    internal Task Completion { get; set; } = Task.CompletedTask;
    internal string? EditValue => Input?.Address.OriginalString ?? _correction;
    public string Host => Input?.Host ?? "输入有误";
    public string Source => string.IsNullOrEmpty(_info.Channel) ? Host : $"{Host}   ·   {_info.Channel}";
    public string Title => _info.Title ?? State switch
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
    public bool CanRetry => !IsBusy && Input != null;
    public bool HasFormats => _info.Formats is { Count: > 0 };
    public IReadOnlyList<StreamFormat> Formats => _info.Formats ?? [];
    public TaskGroup Group => IsBusy ? TaskGroup.Busy : State == ProbeState.Live ? TaskGroup.Ready : TaskGroup.Attention;

    public StreamFormat? Selected
    {
        get => _selected;
        set
        {
            if (value is not null && Set(ref _selected, value))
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
    public string Status => State switch
    {
        ProbeState.Queued => "等待中", ProbeState.Running => "解析中", ProbeState.Live => "直播中",
        ProbeState.Upcoming => "未开播", ProbeState.Ended => "已下播", ProbeState.NotLive => "非直播",
        ProbeState.LoginRequired => "需要登录", ProbeState.NoFormats => "无可用格式",
        ProbeState.Unknown => "状态未知", ProbeState.Invalid => "链接有误",
        ProbeState.Duplicate => "重复链接", ProbeState.TimedOut => "解析超时",
        ProbeState.Cancelled => "已取消", ProbeState.ToolUnavailable => "组件异常",
        _ => "解析失败"
    };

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
