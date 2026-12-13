using System.Diagnostics;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

public enum TaskGroup { All, Busy, Ready, Recording, Attention }

public sealed class TaskCard(int number) : NotifyBase
{
    private StreamInfo _info = new(ProbeState.Queued, "等待解析…");
    private StreamFormat? _selected;
    private StreamFormat? _previousChoice;
    internal Action? ChoiceConfirmed { get; set; }
    private bool NeedsChoice => State == ProbeState.Live && _previousChoice != null && _selected == null;
    private int _preferredHeight;
    private RecordingProgress? _progress;
    private RecordingRequest? _recording;
    private bool _stopping;
    private string? _correction;
    private string _batchNote = "";
    private long _lastBytes;
    private long _lastSample;
    private double _speed;
    public int Number { get; } = number;
    public string NumberText => $"#{Number:00}";
    internal LinkInput? Input { get; private set; }
    internal string? TestKey { get; set; }
    internal CancellationTokenSource? Operation { get; set; }
    internal Task Completion { get; set; } = Task.CompletedTask;
    internal string? EditValue => Input?.Address.OriginalString ?? _correction;
    public string Host => Input?.Host ?? "输入有误";
    private bool IsTest => TestKey != null && Input?.Key == TestKey;
    public string Source
    {
        get
        {
            string host = IsTest ? "本机测试流" : Host;
            string? author = _info.Preview?.Channel ?? _info.Channel;
            if (Input?.Account is { } account)
            {
                string badge = account.WebSignIn == Core.Accounts.WebSignIn.Confirmed ? "已登录" : "账号";
                return string.IsNullOrEmpty(author) ? $"{host}   ·   {badge} {account.Number}" :
                    $"{badge} {account.Number}   ·   {author}   ·   {host}";
            }
            return IsTest ? "本机测试流   ·   共 90 秒" : string.IsNullOrEmpty(author) ? host : $"{host}   ·   {author}";
        }
    }

    public string Title => IsTest && _info.Title == "抖音离线样例" ? $"抖音离线样例 {Number:00} · 本机音画" :
        IsTest ? $"测试直播 {Number:00} · 时间码与提示音" : _info.Preview?.Title ?? _info.Title ?? State switch
    {
        ProbeState.Queued => "等待解析",
        ProbeState.Running => "正在读取直播间",
        ProbeState.Invalid => $"请检查第 {Number} 条链接",
        ProbeState.Duplicate => "该链接已在任务列表中",
        ProbeState.Live => Input?.Account == null ? "直播流" : $"授权直播 {NumberText}",
        ProbeState.Unknown => "媒体流",
        ProbeState.NotLive => "点播视频",
        ProbeState.Upcoming => "等待开播",
        ProbeState.Ended => "直播已结束",
        _ => $"直播任务 {NumberText}"
    };
    internal bool IsAuthorizedRecording => Input?.Account != null && !IsTest;
    internal string RecordingTitle => IsAuthorizedRecording ? $"授权直播 {NumberText}" : Title;
    internal string? RoomTitle => IsAuthorizedRecording ? RecordingName.RoomTitle(_info.Preview?.Title) : null;
    public IReadOnlyList<Uri> Covers { get; private set; } = [];
    public Uri? Thumbnail => Covers.FirstOrDefault();
    public string Message => NeedsChoice ? "原直播场次或画质已变化，请重新选择画质。" : _info.Message;
    public string BatchNote
    {
        get => _batchNote;
        internal set { if (Set(ref _batchNote, value)) Notify(nameof(HasBatchNote)); }
    }
    public bool HasBatchNote => BatchNote != "" && CanRecord;
    public string Identity => $"{NumberText}    {Title}";
    public bool IsRetrying => _progress?.Phase == RecordingPhase.Reconnecting && !_stopping;
    public string SpeedText => IsRetrying || _speed <= 0 ? "" : $"{HistoryEntry.Size((long)_speed)}/s";
    public ProbeState State => _info.State;
    public bool IsBusy => State is ProbeState.Queued or ProbeState.Running;
    public bool CanRetry => !IsRecording && !IsBusy && Input != null;
    public bool ShowRetry => CanRetry && !CanRecord;
    public bool IsRecording => _recording != null;
    public bool Editable => !IsRecording;
    public bool CanRecord => !IsRecording && State == ProbeState.Live &&
        Input is { AuthorizationError: null } && _selected != null;
    public bool CanStop => IsRecording && !_stopping && _progress?.Phase != RecordingPhase.Finalizing;
    public bool CanSimulate => IsTest && CanStop && _progress is { Phase: RecordingPhase.Recording, Elapsed.TotalSeconds: >= 2, Bytes: > 0 };
    public bool RetryEnabled => _recording?.RetryOnDisconnect == true;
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
    public TaskGroup Group => IsBusy ? TaskGroup.Busy : IsRecording ? TaskGroup.Recording :
        State == ProbeState.Live && !NeedsChoice ? TaskGroup.Ready : TaskGroup.Attention;

    public StreamFormat? Selected
    {
        get => _selected;
        set
        {
            if (!IsRecording && value is not null && Set(ref _selected, value))
            {
                if (_previousChoice != null)
                {
                    _previousChoice = null;
                    _batchNote = "";
                    Notify(string.Empty);
                    ChoiceConfirmed?.Invoke();
                    return;
                }
                Notify(nameof(FormatHint));
                Notify(nameof(FormatDetail));
                BatchNote = "";
            }
        }
    }

    public string FormatHint => NeedsChoice ? "请选择画质" : _preferredHeight > 0 && HasFormats && Formats.All(f => f.Height != _preferredHeight)
        ? $"无 {_preferredHeight}p，已回退" : $"{Formats.Count} 种格式";
    public string FormatDetail => _selected?.Detail ?? "";
    public string RetryText => HasFormats ? "重新解析" : "重试";
    public string Status => IsRecording ? RecordingStatus : NeedsChoice ? "待选择" : State switch
    {
        ProbeState.Queued => "等待中", ProbeState.Running => "解析中", ProbeState.Live => "待录制",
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
        RecordingPhase.Reconnecting => $"重试 {_progress.RetryAttempt}/3",
        RecordingPhase.Finalizing => "校验中",
        _ => "录制中"
    };

    internal void SetRecording(RecordingRequest? request)
    {
        _recording = request;
        _lastSample = Stopwatch.GetTimestamp();
        _lastBytes = 0;
        _speed = 0;
        _batchNote = "";
        _stopping = false;
        _progress = request == null ? null : new(RecordingPhase.Checking, TimeSpan.Zero, 0);
        Notify(string.Empty);
    }

    internal void UpdateProgress(RecordingProgress value)
    {
        _progress = value;
        var now = Stopwatch.GetTimestamp();
        var seconds = Stopwatch.GetElapsedTime(_lastSample, now).TotalSeconds;
        if (seconds >= 1)
        {
            _speed = Math.Max(0, (value.Bytes - _lastBytes) / seconds);
            _lastBytes = value.Bytes;
            _lastSample = now;
        }
        Notify(nameof(Status));
        Notify(nameof(CanStop));
        Notify(nameof(CanSimulate));
        Notify(nameof(IsRetrying));
        Notify(nameof(SpeedText));
        Notify(nameof(ProgressLabel));
        Notify(nameof(Percent));
    }

    internal void MarkStopping()
    {
        _stopping = true;
        Notify(nameof(Status));
        Notify(nameof(CanStop));
        Notify(nameof(CanSimulate));
        Notify(nameof(IsRetrying));
        Notify(nameof(SpeedText));
    }

    internal void MarkEnded() => Apply(_info with
    {
        State = ProbeState.Ended, Message = "直播流已结束，录制结果可在历史中查看。", Formats = null
    });

    internal void Reset(LinkInput? input, string original, int preferredHeight, bool keepChoice = false)
    {
        _previousChoice = keepChoice && input?.IsDouyinRoom == true && input.Key == Input?.Key &&
            input.Account == Input.Account ? _selected?.WithoutSources() ?? _previousChoice : null;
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
        Covers = info.Preview?.Covers ?? (info.Thumbnail is { } address ? [address] : []);
        _batchNote = "";
        if (_previousChoice != null && info.State == ProbeState.Live)
        {
            _selected = Formats.FirstOrDefault(_previousChoice.Matches);
            if (_selected != null) _previousChoice = null;
        }
        else
        {
            _selected = StreamFormat.Preferred(Formats, _preferredHeight);
        }
        Notify(string.Empty);
    }
}
