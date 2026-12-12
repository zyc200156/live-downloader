using System.Text;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Tests;

internal static class LogChecks
{
    public static async Task RunAsync(string root)
    {
        var log = new SessionLog();
        var channel = log.ForTask(7);
        const string token = "private-id-937";
        string url = $"https://example.test/{token}?sign={token}";
        string path = $@"C:\Users\{token}\desktop\{token}.mp4";
        channel.Command(Tool.FFmpeg, ["-i", url, "-c", "copy", path, @"\\.\pipe\secret", "--cookies", token]);
        channel.Output(Tool.YtDlp, $$"""
            {"title":"{{token}}","url":"{{url}}","http_headers":{"Cookie":"{{token}}"},"live_status":"is_live",
             "width":1920,"height":1080,"fps":59.94,"formats":[{"video_id":"{{token}}"}]}
            """);
        channel.Output(Tool.FFprobe, $$"""
            {"streams":[{"codec_type":"video","codec_name":"h264","width":640,"start_time":"{{token}}"}],
             "format":{"filename":"{{url}}","duration":"6.25"} }
            """);
        channel.Output(Tool.FFmpeg, "frame=" + token);
        channel.Output(Tool.FFmpeg, "unknown=" + token);
        channel.Output(Tool.FFmpeg, "speed=1.05x");
        channel.Output(Tool.FFmpeg, "out_time=00:00:06.250000");
        string messages = $"WARNING: HTTP Error 403 {url}\r\nCookie: {token}\nAuthorization: Bearer {token}\n" +
            new string('z', 10000) + path + "\nNo space left " + token;
        using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(messages)));
        string limited = await DiagnosticReader.ReadAsync(reader, channel, Tool.YtDlp, 17);
        Assert.Equal(17, limited.Length, "bounded diagnostic input");
        channel.ErrorLine(Tool.YtDlp, "Reading URLs from STDIN - EOF (Ctrl+Z) to end:");
        var entries = log.Since(0);
        Assert.True(!entries.Any(x => x.Message.Contains("STDIN")), "informational notices are raw only");
        Assert.Equal(1, entries.Count(x => x.Matches(LogLevel.CMD, "FFMPEG")), "level and case-insensitive keyword");
        Assert.Equal(1, entries.Count(x => x.Matches(LogLevel.WARN, "#07")), "task filter");
        Assert.True(!entries.Any(x => x.Matches(LogLevel.INFO, "Cookie")), "untrusted diagnostic reached log");
        var before = log.Snapshot();
        string raw = string.Join('\n', before.Lines);
        foreach (string expected in new[] { "yt-dlp:stdout", "is_live", "ffprobe:stdout", "h264",
                     "Reading URLs from STDIN", "speed=1.05x", "out_time=00:00:06.250000", "HTTP 403", "磁盘空间不足" })
            Assert.True(raw.Contains(expected), "missing safe field " + expected);
        AssertPrivate(raw);
        AssertPrivate(string.Join('\n', entries.Select(x => x.Line)));
        Assert.Passed("safe command, JSON projection, stderr diagnostics, progress, levels and keyword");

        await Task.WhenAll(Enumerable.Range(1, 6).Select(n => Task.Run(() =>
        {
            for (int i = 0; i < 1100; i++) log.ForTask(n).Output(Tool.FFmpeg, $"frame={i}");
        })));
        var snapshot = log.Snapshot();
        Assert.Equal(before.Count + 6600, snapshot.Count, "all concurrent output retained");
        Assert.Equal(raw, string.Join('\n', before.Lines), "snapshot changed after preview");
        string[] lines = snapshot.Lines.ToArray();
        for (int i = 1; i <= 6; i++)
        {
            string mark = $"[#{i:00}] [ffmpeg:stdout] frame=";
            Assert.True(lines.Where(line => line.Contains(mark)).Select(line => int.Parse(line.Split('=').Last()))
                .SequenceEqual(Enumerable.Range(0, 1100)), "input order");
        }

        var folder = Directory.CreateDirectory(Path.Combine(root, "日志导出")).FullName;
        var path1 = Path.Combine(folder, "原始日志.log");
        var path2 = Path.Combine(folder, "筛选.txt");
        LogExport.Save(path1, snapshot.Lines);
        var filtered = entries.Where(e => e.Matches(LogLevel.WARN, "403")).Select(e => e.Line).ToArray();
        LogExport.Save(path2, filtered);
        var utf8 = new UTF8Encoding(true, true);
        Assert.True(File.ReadAllLines(path1, utf8).SequenceEqual(lines), "raw export equals preview");
        Assert.True(File.ReadAllLines(path2, utf8).SequenceEqual(filtered), "filtered export");
        Assert.True(File.ReadAllBytes(path2).AsSpan().StartsWith(utf8.GetPreamble()), "UTF-8 signature");
        try { LogExport.Save(path2, Failing(), replace: true); throw new Exception("write should fail"); }
        catch (IOException) { }
        Assert.True(File.ReadAllLines(path2).SequenceEqual(filtered) && Directory.GetFiles(folder).Length == 2,
            "failed save preserved previous file and removed staging file");
        Assert.Passed("concurrent log order, immutable paged preview and atomic UTF-8 exports");

        static IEnumerable<string> Failing()
        {
            yield return "incomplete";
            throw new IOException("disk full", unchecked((int)0x80070070));
        }
    }

    public static void AssertPrivate(string content)
    {
        foreach (string fragment in new[] { "private-id-937", "private-test", "http://", "https://", "127.0.0.1",
                     @"C:\", @"\\.\pipe\", "Cookie", "Bearer", "Authorization", "secret", "token=" })
            Assert.True(!content.Contains(fragment, StringComparison.OrdinalIgnoreCase), "sensitive field in output");
    }
}
