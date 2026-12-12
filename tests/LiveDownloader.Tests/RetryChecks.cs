using System.Collections.Concurrent;
using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class RetryChecks
{
    public static async Task ReadsAsync(string root)
    {
        string path = Path.Combine(root, "old-settings.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { DirectoryPath = root, DefaultHeight = 0, RecordingLimit = 2 }));
        var store = new PreferenceStore(path);
        var saved = store.Load(out var warning);
        Assert.True(warning == null && saved.RetryOnDisconnect, "older preferences enable retry");
        Assert.True(store.TrySave(saved with { RetryOnDisconnect = false }, out _)
            && !store.Load(out _).RetryOnDisconnect, "persist disabled retry");

        byte[] data = Enumerable.Range(0, 156781).Select(i => (byte)(i % 197)).ToArray();
        await using var server = new LocalHls(_ => data);
        if (!LinkInput.TryCreate(server.BaseUrl + "/test.m3u8", out var input)) throw new InvalidOperationException();
        var track = new MediaTrack(input.Address, true, null, null, null);
        var part = new MediaPart(new Uri(input.Address, "s001.ts?token=private-test"));
        int requests = 0;
        var log = new SessionLog();
        var source = new MediaSource(input, log.ForTask(1), true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var token = timeout.Token;
        using var target = new MemoryStream();
        server.Intercept = (_, bytes) => ++requests switch
        {
            1 => new(bytes[..19007], Announced: bytes.Length),
            2 => new(bytes[..120900], Announced: bytes.Length),
            _ => new(bytes)
        };
        await source.CopyAsync(track, part, target, token);
        Assert.Equal(3, requests, "two truncated responses and one success");
        Assert.True(data.SequenceEqual(target.ToArray()), "no skipped or repeated bytes");
        requests = 0;
        target.SetLength(0);
        server.Intercept = (_, bytes) => ++requests == 1
            ? new(bytes[..9000], Announced: bytes.Length)
            : new([1, .. bytes.AsSpan(1)]);
        try { await source.CopyAsync(track, part, target, token); throw new Exception("changed prefix accepted"); }
        catch (RecordingException e) { Assert.True(e.Message.Contains("内容发生变化"), "prefix error"); }
        Assert.Equal(9000L, target.Length, "changed media was not appended");
        Assert.Passed("legacy retry setting, two partial HLS transfers, verified prefix and source changes");

        requests = 0;
        server.Intercept = (_, _) => { requests++; return new([], "503 Unavailable"); };
        try
        {
            await new MediaSource(input, retry: false).CopyAsync(track, part, Stream.Null, token);
            throw new Exception("disabled retry");
        }
        catch (RecordingException ex) { Assert.True(ex.Message.Contains("未启用"), "retry disabled message"); }
        Assert.Equal(1, requests, "disabled retry made exactly one request");

        requests = 0;
        using var stop = new CancellationTokenSource();
        source.Retry.Changed = attempt => { if (attempt > 0) stop.Cancel(); };
        try { await source.CopyAsync(track, part, Stream.Null, stop.Token); throw new Exception("stop ignored"); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Assert.Equal(1, requests, "stop during backoff");
        source.Retry.Changed = null;

        requests = 0;
        server.Intercept = (_, _) => { requests++; return new([], "403 Forbidden"); };
        try { await source.CopyAsync(track, part, Stream.Null, token); throw new Exception("expired accepted"); }
        catch (RecordingException ex) { Assert.True(ex.Message.Contains("失效"), "expired URL"); }
        Assert.Equal(1, requests, "expired access is not retried");
        LogChecks.AssertPrivate(string.Join('\n', log.Snapshot().Lines));
        Assert.Passed("retry disabled, cancellation during backoff, terminal HTTP response and safe logs");
        await RangesAsync(server, input, source, data, token);
    }

    private static async Task RangesAsync(LocalHls server, LinkInput input, MediaSource source, byte[] data,
        CancellationToken token)
    {
        var track = new MediaTrack(input.Address, false, null, null, null);
        var part = new MediaPart(new Uri(input.Address, "test.flv"));
        var received = new ConcurrentQueue<string>();
        server.HeaderReceived = received.Enqueue;
        const int start = 39083;
        const string headers = "ETag: \"same-media\"\r\nAccept-Ranges: bytes\r\n";
        foreach (string mode in new[] { "exact", "wrong-offset", "short", "changed", "unsupported" })
        {
            received.Clear();
            int count = 0;
            server.Intercept = (_, bytes) =>
            {
                if (++count == 1) return new(bytes[..start], Announced: bytes.Length,
                    Headers: mode == "unsupported" ? "" : headers);
                int first = mode == "wrong-offset" ? start + 3 : start;
                int end = mode == "short" ? bytes.Length - 100 : bytes.Length;
                string head = mode == "changed" ? headers.Replace("same-media", "different") : headers;
                return new(bytes[first..end], "206 Partial Content",
                    Headers: head + $"Content-Range: bytes {first}-{end - 1}/{bytes.Length}\r\n");
            };
            using var dest = new MemoryStream();
            try
            {
                await source.CopyAsync(track, part, dest, token);
                Assert.True(mode == "exact" && data.SequenceEqual(dest.ToArray()), "exact FLV transfer");
            }
            catch (RecordingException ex)
            {
                Assert.True(mode != "exact" && ex.Message.Contains("续传") && dest.Length == start,
                    "unsafe FLV continuation refused");
            }
            if (mode == "unsupported") Assert.Equal(1, count, "no blind append to HTTP-FLV");
            else Assert.True(count == 2 && received.Contains($"Range: bytes={start}-") &&
                received.Contains("If-Range: \"same-media\""), "exact range headers");
        }

        int attempts = 0;
        server.Intercept = (_, bytes) => { attempts++; return new(bytes); };
        using var fullDisk = new FullDisk();
        fullDisk.Write([3, 5, 7]);
        try { await source.CopyAsync(track, part, fullDisk, token); throw new Exception("storage failure ignored"); }
        catch (RecordingException ex) { Assert.True(ex.Message.Contains("磁盘空间不足"), "disk failure classification"); }
        Assert.Equal(1, attempts, "local write failure is never a network retry");
        Assert.True(fullDisk.ToArray().SequenceEqual(new byte[] { 3, 5, 7 }), "retain data written before disk full");
        Assert.Passed("HTTP-FLV range and validator, changed/short/unsupported response, no retry on disk full");
    }

    private sealed class FullDisk : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken token = default) =>
            ValueTask.FromException(new IOException("disk full", unchecked((int)0x80070070)));
    }

    public static async Task RecordingAsync(RecordingOrigin stream, Recorder recorder,
        RecordingRequest request, RecordingResult first)
    {
        var log = new SessionLog();
        request = request with { Log = log.ForTask(12) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        int failures = 0;
        stream.Requests.Clear();
        stream.Intercept = (path, bytes) => path == "/s006.ts" && ++failures == 1
            ? new(bytes[..(bytes.Length / 2)], Announced: bytes.Length) : new(bytes);
        var capture = new Capture();
        var recovered = await recorder.RecordAsync(request, capture, timeout.Token);
        Assert.Equal(RecordingOutcome.Completed, recovered.Outcome, recovered.Message);
        Assert.True(capture.Attempts.SequenceEqual([1]), "one retry notification");
        Assert.Equal(await stream.MediaHashAsync(first.FilePath!), await stream.MediaHashAsync(recovered.FilePath!),
            "same decoded picture and audio after reconnect");
        Assert.Passed("real recording recovers a truncated segment with matching decoded media");

        stream.Requests.Clear();
        failures = 0;
        stream.Intercept = (path, bytes) =>
        {
            if (path != "/s006.ts") return new(bytes);
            failures++;
            return new([], "503 Service Unavailable");
        };
        capture = new Capture();
        var failed = await recorder.RecordAsync(request, capture, timeout.Token);
        Assert.True(failed.Outcome == RecordingOutcome.Interrupted && failed.FilePath != null &&
            failed.FilePath.EndsWith(".part.mkv") && failed.Bytes > 0 && failed.Message.Contains("3 次"),
            "retry exhaustion preserves partial media " + failed.Message);
        Assert.Equal(4, failures, "one request plus three retries");
        Assert.True(capture.Attempts.SequenceEqual([1, 2, 3]), "three retry notifications");
        var raw = string.Join('\n', log.Snapshot().Lines);
        LogChecks.AssertPrivate(raw);
        Assert.True(raw.Contains("ffmpeg:stdout") && raw.Contains("ffprobe:stdout") &&
            raw.Contains("重试 3/3") && raw.Contains("HTTP 503"), "real tool output and retry details");
        stream.Intercept = null;
        Assert.Passed("three real retries exhausted, .part retained and typed FFmpeg / ffprobe output");
    }

    private sealed class Capture : IProgress<RecordingProgress>
    {
        private readonly ConcurrentQueue<int> _attempts = [];
        public IEnumerable<int> Attempts => _attempts.Distinct();
        public void Report(RecordingProgress value)
        {
            if (value.Phase == RecordingPhase.Reconnecting) _attempts.Enqueue(value.RetryAttempt);
        }
    }
}
