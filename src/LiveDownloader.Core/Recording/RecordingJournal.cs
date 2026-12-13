using System.Text.Json;

namespace LiveDownloader.Core.Recording;

/// <summary>Each recording owns an exclusive sidecar from just before launch until history is durable.</summary>
internal sealed class RecordingJournal(string directory) : IDisposable
{
    private FileStream? _marker;

    public void Begin(RecordingResult attempt)
    {
        if (!attempt.Recoverable || _marker != null) throw new InvalidOperationException();
        Directory.CreateDirectory(directory);
        _marker = new FileStream(Path.Combine(directory, $"{attempt.Id:N}.pending"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            JsonSerializer.Serialize(_marker, attempt);
            _marker.Flush(flushToDisk: true);
        }
        catch
        {
            Complete();
            throw;
        }
    }

    public void Complete()
    {
        if (_marker == null) return;
        string name = _marker.Name;
        Dispose();
        try { File.Delete(name); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // An abnormal exit releases the handle but leaves the checkpoint. Never treat another window's live file as stale.
    public static RecordingResult? Inspect(string path)
    {
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (reader.Length > 65536) throw new InvalidDataException();
        var entry = JsonSerializer.Deserialize<RecordingResult>(reader);
        if (entry is not { Recoverable: true, FilePath: { } source, Title: not null, Quality: not null, Message: not null } ||
            !Path.GetFileName(path).Equals($"{entry.Id:N}.pending", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        if (File.Exists(Path.ChangeExtension(path, ".json"))) return null;
        if (File.Exists(source))
        {
            long size = new FileInfo(source).Length;
            return entry with { Bytes = size, Message = size == 0 ? "上次退出时尚未写入媒体数据。" : entry.Message };
        }
        // A crash between final rename and history commit leaves an already-verified file.
        string final = Recorder.FinalPath(source, entry.NameTime ?? entry.Started, entry.Title, entry.Id);
        if (File.Exists(final) && new FileInfo(final).Length is > 0 and var bytes)
            return entry with { FilePath = final, Bytes = bytes, Outcome = RecordingOutcome.Completed,
                Message = "上次退出前已完成文件校验，已找回成片。" };
        return entry with { Message = "上次录制未完成，尚未找到片段。请检查存储设备或目录。" };
    }

    public void Dispose()
    {
        _marker?.Dispose();
        _marker = null;
    }
}
