using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core.Logging;

/// <summary>Explicit routing, shared by the two feeds of a task. The default value disables logging.</summary>
public readonly struct LogChannel
{
    private readonly SessionLog? _session;
    private readonly int _number;
    internal LogChannel(SessionLog session, int number) => (_session, _number) = (session, number);

    public void ParserUpdate(string status, string version, string? error) =>
        Write(error != null ? LogLevel.ERROR : LogLevel.INFO, $"yt-dlp {version}  ·  {status}" +
            (error == null ? "" : $"  ·  {error}"));

    public void AccountChanged(bool removed) =>
        Write(LogLevel.INFO, removed ? "已移除站点授权" : "已更新站点授权");

    public void Parsed(ProbeState state, int count = 0)
    {
        var (level, text) = state switch
        {
            ProbeState.Running => (LogLevel.INFO, "开始解析"),
            ProbeState.Live => (LogLevel.OK, $"正在直播，解析到 {count} 种画质"),
            ProbeState.Upcoming => (LogLevel.INFO, "尚未开播"),
            ProbeState.Ended => (LogLevel.INFO, "直播已结束"),
            ProbeState.NotLive => (LogLevel.WARN, "点播内容"),
            ProbeState.Cancelled => (LogLevel.INFO, "已取消解析"),
            ProbeState.Unknown => (LogLevel.WARN, "无法确认直播状态"),
            ProbeState.LoginRequired => (LogLevel.WARN, "需要登录或会员权限"),
            ProbeState.Invalid => (LogLevel.WARN, "链接或输入格式无效"),
            ProbeState.Duplicate => (LogLevel.WARN, "跳过重复链接"),
            ProbeState.NoFormats => (LogLevel.WARN, "没有可用的音视频格式"),
            ProbeState.TimedOut => (LogLevel.ERROR, "解析超时"),
            ProbeState.ToolUnavailable => (LogLevel.ERROR, "解析组件不可用"),
            _ => (LogLevel.ERROR, "解析失败")
        };
        Write(level, text);
    }

    public void Checked(bool ready) => Write(ready ? LogLevel.OK : LogLevel.WARN,
        ready ? "录制条件复核通过" : "未通过录制条件复核或已取消");
    public void Stopping() => Write(LogLevel.INFO, "收到停止请求，正在收尾");
    public void HistoryWarning() => Write(LogLevel.WARN, "历史记录无法读取或保存");
    public void TestDrop(bool longDrop) => Write(LogLevel.INFO, longDrop ? "本机信号将连续断线" : "本机信号将短时断线");

    internal void Write(LogLevel level, string message) => _session?.Append(_number, level, level.ToString(), message);

    internal void Command(Tool tool, IEnumerable<string> args)
    {
        if (_session == null) return;
        string command = $"{Name(tool)} {ToolOutput.Arguments(args)}";
        if (tool == Tool.YtDlp) command += "  [链接由标准输入传入]";
        _session.Append(_number, LogLevel.CMD, "cmd", command);
    }

    internal void ErrorLine(Tool tool, string line)
    {
        if (_session == null || string.IsNullOrWhiteSpace(line)) return;
        string text = ToolOutput.Diagnostic(line);
        // yt-dlp also writes informational notices and continuations to stderr.
        LogLevel? level = line.StartsWith("WARNING", StringComparison.OrdinalIgnoreCase) ? LogLevel.WARN :
            tool != Tool.YtDlp || line.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase) ? LogLevel.ERROR : null;
        _session.Append(_number, level, Name(tool) + ":stderr", $"{Name(tool)}  {text}");
    }

    internal void Output(Tool tool, string line)
    {
        if (_session == null || line.Length == 0) return;
        string safe = tool == Tool.FFmpeg ? ToolOutput.Progress(line) : ToolOutput.Json(tool, line);
        _session.Append(_number, null, Name(tool) + ":stdout", safe);
    }

    internal void Exit(Tool tool, int code) =>
        _session?.Append(_number, null, Name(tool) + ":process", $"exit code {code}");

    internal void Progress(TimeSpan elapsed, long bytes) => Write(LogLevel.INFO,
        $"录制中  ·  {(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}  ·  {bytes / 1048576d:0.00} MiB");

    private static string Name(Tool tool) => tool switch
    {
        Tool.YtDlp => "yt-dlp",
        Tool.FFmpeg => "ffmpeg",
        _ => "ffprobe"
    };
}

internal enum Tool { YtDlp, FFmpeg, FFprobe }
