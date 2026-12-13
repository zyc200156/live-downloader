using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace LiveDownloader.Core.Logging;

public enum LogLevel { INFO, CMD, OK, WARN, ERROR }

public sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string TaskName, string Message)
{
    public string Clock => Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
    public string Line => $"{Time:yyyy-MM-dd HH:mm:ss.fff zzz}\t{Level}\t{TaskName}\t{Message}";
    public bool Matches(LogLevel? level, string query) =>
        (level == null || Level == level) && (query.Length == 0 || Line.Contains(query, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One window, one ordered session. Only projected fields reach this buffer.</summary>
public sealed class SessionLog
{
    private readonly Lock _gate = new();
    private readonly List<LogEntry> _entries = [];
    private readonly List<byte[]> _blocks = [];
    private readonly List<string> _tail = [];

    public SessionLog() => Append(0, LogLevel.INFO, "app", $"会话已开始  ·  随包 yt-dlp {YtDlpProbe.Version}  ·  FFmpeg 9.1");

    public LogChannel ForTask(int number = 0) => new(this, number);

    public LogEntry[] Since(int offset)
    {
        lock (_gate) return _entries.Skip(offset).ToArray();
    }

    public LogSnapshot Snapshot()
    {
        lock (_gate) return new([.. _blocks], [.. _tail]);
    }

    internal void Append(int number, LogLevel? level, string source, string text)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.Now;
            string task = number > 0 ? $"#{number:00}" : "系统";
            if (level is { } visible) _entries.Add(new(now, visible, task, text));
            _tail.Add($"[{now:yyyy-MM-dd HH:mm:ss.fff zzz}] [{task}] [{source}] {text}");
            if (_tail.Count < LogSnapshot.PageSize) return;

            // Progress output is repetitive. Seal full pages once, keeping them in memory.
            using var data = new MemoryStream();
            using (var compressor = new BrotliStream(data, CompressionLevel.Fastest))
            using (var writer = new StreamWriter(compressor, new UTF8Encoding(false)))
                foreach (string line in _tail) writer.WriteLine(line);
            _blocks.Add(data.ToArray());
            _tail.Clear();
        }
    }
}

/// <summary>The preview and save operation share the same immutable cut of the session.</summary>
public sealed class LogSnapshot
{
    internal const int PageSize = 256;
    private readonly byte[][] _blocks;
    private readonly string[] _tail;

    internal LogSnapshot(byte[][] blocks, string[] tail) => (_blocks, _tail) = (blocks, tail);
    public int Count => _blocks.Length * PageSize + _tail.Length;
    public int PageCount => _blocks.Length + (_tail.Length > 0 ? 1 : 0);

    public IEnumerable<string> Page(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, PageCount);
        if (index == _blocks.Length)
        {
            foreach (var line in _tail) yield return line;
            yield break;
        }
        using var data = new MemoryStream(_blocks[index], writable: false);
        using var reader = new StreamReader(new BrotliStream(data, CompressionMode.Decompress), Encoding.UTF8);
        while (reader.ReadLine() is { } line) yield return line;
    }

    public IEnumerable<string> Lines => Enumerable.Range(0, PageCount).SelectMany(Page);
}
