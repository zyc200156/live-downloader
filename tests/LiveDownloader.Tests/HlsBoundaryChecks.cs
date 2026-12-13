using System.Globalization;
using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class HlsBoundaryChecks
{
    public static async Task RunAsync(string folder, string tools)
    {
        await using var signal = new RecordingOrigin(folder, tools) { Fragmented = true, IsEvent = false };
        var info = signal.Info();
        var service = new Recorder(new FakeProbe((_, _) => Task.FromResult(info)), tools);
        var log = new SessionLog();
        var request = new RecordingRequest(signal.Input, "分片测试", info.Formats!.Single(), folder,
            RecordingContainer.Mkv, StartPoint.Current, TimeSpan.FromSeconds(10)) { Log = log.ForTask() };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var progress = new Progress<RecordingProgress>();
        foreach (bool earlyEnd in new[] { false, true })
        {
            await signal.PrepareMovingFragmentsAsync(earlyEnd);
            foreach (var container in new[] { RecordingContainer.Mkv, RecordingContainer.Mp4 })
            {
                signal.Requests.Clear();
                var result = await service.RecordAsync(request with { Container = container }, progress, timeout.Token);
                int seconds = earlyEnd ? 8 : 10;
                Assert.True(result.Outcome == RecordingOutcome.Completed && result.ReachedEnd == earlyEnd &&
                    Math.Abs(result.Duration.TotalSeconds - seconds) < 0.15,
                    $"{container}, {result.Duration}, {result.Message}");
                var reads = signal.Requests.ToArray();
                Assert.True(reads.Take(3).SequenceEqual(new[] { "init.mp4", "m005.m4s", "m006.m4s" }) &&
                    reads.Distinct().Count() == reads.Length, "consume the opening exactly once");
                await CheckFramesAsync(tools, folder, result.FilePath!, seconds);
            }
        }
        string lines = string.Join('\n', log.Snapshot().Lines);
        Assert.True(lines.Contains("首个关键帧") && !lines.Contains("private-test") && !lines.Contains("m005.m4s"),
            "sanitized opening diagnostics");
        Assert.Passed("moving fMP4 HLS mid-GOP start and audio-only tail, MKV/MP4 first and last decoded frames, 10 s vs 8 s");

        signal.Requests.Clear();
        signal.Intercept = (name, body) => name.EndsWith("m005.m4s") ? new([], "403 Forbidden") : new(body);
        var blocked = await service.RecordAsync(request, progress, timeout.Token);
        Assert.True(blocked.Outcome == RecordingOutcome.Interrupted && blocked.FilePath == null &&
            blocked.Message.Contains("访问被拒绝"), "opening error with no output or pending writer");
        signal.Intercept = null;
        signal.KeepLive = true;
        signal.Requests.Clear();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var pending = service.RecordAsync(request, progress, stop.Token);
        for (int i = 0; i < 100 && !signal.Requests.Contains("m005.m4s") && !pending.IsCompleted; i++)
            await Task.Delay(40);
        Assert.True(signal.Requests.Contains("m005.m4s"), "started from dependent fragment");
        await stop.CancelAsync();
        var cancelled = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(cancelled.Outcome == RecordingOutcome.Stopped && cancelled.FilePath == null,
            "stop while waiting for first keyframe");
        Assert.Passed("HLS access denial and cancellation before the first keyframe release both pipes");

        signal.Requests.Clear();
        signal.IsEvent = true;
        signal.InitialCount = 8;
        var options = await service.CheckAsync(signal.Input, request.Format, timeout.Token);
        using var manual = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var active = service.RecordAsync(request with { Start = StartPoint.Beginning,
            BeginningId = options.BeginningId, Limit = null }, progress, manual.Token);
        for (int i = 0; i < 150 && !signal.Requests.Contains("m007.m4s") && !active.IsCompleted; i++)
            await Task.Delay(40);
        Assert.True(signal.Requests.Contains("m007.m4s"), "active fMP4 stream");
        await Task.Delay(200);
        await manual.CancelAsync();
        var stopped = await active.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(stopped.Outcome == RecordingOutcome.Stopped && stopped.Playable, stopped.Message);
        await signal.DecodeAsync(stopped.FilePath!);
        Assert.True(Math.Abs(stopped.Duration.TotalSeconds - 8) < 0.15, $"manual stop: {stopped.Duration}");
        Assert.Passed("fMP4 EVENT starts at the opening keyframe and supports manual stop after playback begins");

        signal.IsEvent = signal.KeepLive = false;
        signal.InitialCount = 6;
        await signal.PrepareMovingFragmentsAsync(earlyVideoEnd: false, reordered: true);
        foreach (var container in new[] { RecordingContainer.Mkv, RecordingContainer.Mp4 })
        {
            signal.Requests.Clear();
            var result = await service.RecordAsync(request with { Container = container }, progress, timeout.Token);
            Assert.True(result.Outcome == RecordingOutcome.Completed && Math.Abs(result.Duration.TotalSeconds - 10) < 0.15,
                $"{container} with B-frames, {result.Duration}, {result.Message}");
            await CheckFramesAsync(tools, folder, result.FilePath!, 10, reordered: true);
        }
        Assert.Passed("fMP4 HLS at 30 fps keeps the first keyframe when the audio start falls between video ticks");
    }

    private static async Task CheckFramesAsync(string tools, string folder, string file, int seconds, bool reordered = false)
    {
        using var probe = MediaTools.Launch(Path.GetFullPath(Path.Combine(tools, "ffprobe.exe")), folder,
            ["-v", "error", "-protocol_whitelist", "file", "-format_whitelist", "matroska,webm,mov",
             "-show_entries", "frame=media_type,best_effort_timestamp_time,key_frame,duration_time",
             "-of", "json", "-i", file]);
        var stdout = probe.StandardOutput.ReadToEndAsync();
        var stderr = probe.StandardError.ReadToEndAsync();
        try { await probe.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12)); }
        finally { MediaTools.Kill(probe); }
        Assert.True(probe.ExitCode == 0 && (await stderr).Length == 0, "complete decode: " + await stderr);
        using var report = JsonDocument.Parse(await stdout);
        var frames = report.RootElement.GetProperty("frames").EnumerateArray().ToArray();
        static double Time(JsonElement frame, string field = "best_effort_timestamp_time") =>
            double.Parse(frame.GetProperty(field).GetString()!, CultureInfo.InvariantCulture);
        var video = frames.Where(f => f.Text("media_type") == "video").ToArray();
        var audio = frames.Where(f => f.Text("media_type") == "audio").ToArray();
        if (reordered)
        {
            Assert.True(video.Length >= 294 && video[0].GetProperty("key_frame").GetInt32() == 1 &&
                Time(video[0]) < 0.1 && Math.Abs(Time(video[0]) - Time(audio[0])) < 0.1 &&
                Math.Abs(Time(video[^1]) + 1 / 30d - seconds) < 0.15 &&
                Math.Abs(Time(audio[^1]) + Time(audio[^1], "duration_time") - seconds) < 0.1,
                $"first GOP and final frames present, {video.Length} video frames");
            return;
        }
        Assert.True(video.Length == seconds * 25 && video[0].GetProperty("key_frame").GetInt32() == 1,
            $"first frame decodable, {video.Length} frames in {seconds} seconds");
        for (int i = 0; i < video.Length; i++)
            Assert.True(Math.Abs(Time(video[i]) - i / 25d) < 0.01, $"video timestamp {i}, {Time(video[i])}");
        Assert.True(Math.Abs(Time(audio[0])) < 0.05 &&
            Math.Abs(Time(audio[^1]) + Time(audio[^1], "duration_time") - seconds) < 0.05, "no audio-only ends");
    }
}
