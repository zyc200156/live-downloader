using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

/// <summary>Keep the verified files locked against replacement until both subprocesses exit.</summary>
internal sealed class MediaTools : IDisposable
{
    private readonly List<FileStream> _handles = [];
    public string FFmpeg { get; }
    public string FFprobe { get; }
    private const string Missing = "录制组件缺失或校验失败，请完整解压 Windows 验证包。";

    private MediaTools(string directory)
    {
        FFmpeg = Path.GetFullPath(Path.Combine(directory, "ffmpeg.exe"));
        FFprobe = Path.GetFullPath(Path.Combine(directory, "ffprobe.exe"));
    }

    public static async Task<MediaTools> OpenAsync(string directory, CancellationToken token)
    {
        var tools = new MediaTools(directory);
        try
        {
            using var stream = typeof(MediaTools).Assembly.GetManifestResourceStream("media-tools.json")
                ?? throw new RecordingException(Missing);
            using var doc = JsonDocument.Parse(stream);
            foreach (string path in new[] { tools.FFmpeg, tools.FFprobe })
            {
                var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                tools._handles.Add(file);
                var bytes = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
                if (!Convert.ToHexString(bytes).Equals(doc.RootElement.Text(Path.GetFileName(path)),
                        StringComparison.OrdinalIgnoreCase))
                    throw new RecordingException(Missing);
            }
            return tools;
        }
        catch (OperationCanceledException) { tools.Dispose(); throw; }
        catch { tools.Dispose(); throw new RecordingException(Missing); }
    }

    public static Process Launch(string program, string folder, IEnumerable<string> args, bool input = false)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardInput = input, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        if (input) start.StandardInputEncoding = new UTF8Encoding(false);
        start.Environment.Remove("FFREPORT");
        foreach (string arg in args) start.ArgumentList.Add(arg);
        try { return Process.Start(start) ?? throw new RecordingException(Missing); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new RecordingException("无法启动媒体组件，请检查工具文件和目录权限。");
        }
    }

    internal static async Task<string> ReadDiagnosticAsync(StreamReader reader, LogChannel log)
    {
        string result = "封装失败，请检查直播源或改用其他画质。";
        await DiagnosticReader.ReadAsync(reader, log, Tool.FFmpeg, inspect: line =>
        {
            if (result == "磁盘空间不足。") return;
            if (line.Contains("No space left", StringComparison.OrdinalIgnoreCase)) result = "磁盘空间不足。";
            else if (line.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)) result = "保存目录不可写。";
            else if (line.Contains("matches no streams", StringComparison.OrdinalIgnoreCase)) result = "未检测到需要的视频或音频轨道。";
            else if (line.Contains("not currently supported", StringComparison.OrdinalIgnoreCase)) result = "当前编码不兼容该封装格式，请尝试 MKV。";
        }).ConfigureAwait(false);
        return result;
    }

    public static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }
    }

    public void Dispose()
    {
        foreach (var handle in _handles) handle.Dispose();
        _handles.Clear();
    }
}
