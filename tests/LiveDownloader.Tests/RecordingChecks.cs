using System.Collections.Concurrent;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class RecordingChecks
{
    public static async Task RunAsync(string root, string? tools, string? tool)
    {
        Playlists();
        if (tools == null) return;

        var folder = Directory.CreateDirectory(Path.Combine(root, "成片 movies")).FullName;
        await using var stream = new RecordingOrigin(root, tools);
        await stream.PrepareAsync();
        var progress = new Capture();
        int height = 180;
        var probe = new FakeProbe((_, _) => Task.FromResult(stream.Info(height)));
        var service = new Recorder(probe, tools);
        var selection = stream.Info().Formats!.Single();
        var choices = await service.CheckAsync(stream.Input, selection, default);
        Assert.True(choices.CanRewind && !choices.CanUseMp4, choices.Explanation);
        var fromStart = new RecordingRequest(stream.Input, "画面/与:音频?", selection, folder,
            RecordingContainer.Mkv, StartPoint.Beginning, null, choices.BeginningId);
        var head = await RecordAsync(service, fromStart, progress);
        Assert.True(head.ReachedEnd, "the recording ended with the stream");
        await VerifyAsync(head, stream, 12, "s000.ts");
        Assert.True(progress.Values.Any(p => p.Phase == RecordingPhase.Recording && p.Bytes > 0) &&
            progress.Values.Last().Phase == RecordingPhase.Finalizing, "recording progress");
        Assert.Passed("EVENT from first frame to ENDLIST, real MKV audio/video decode and progress");
        await RetryChecks.RecordingAsync(stream, service, fromStart, head);

        stream.Requests.Clear();
        stream.IsEvent = false;
        IStreamProbe real = tool == null ? probe : new YtDlpProbe(tool);
        var fresh = await real.InspectAsync(stream.Input, default);
        Assert.Equal(ProbeState.Live, fresh.State, fresh.Message);
        var liveService = new Recorder(real, tools);
        var current = fromStart with { Format = fresh.Formats!.Single(), Start = StartPoint.Current,
            BeginningId = null, Limit = TimeSpan.FromSeconds(3) };
        var moving = await liveService.CheckAsync(stream.Input, current.Format, default);
        Assert.True(moving.CanStart && !moving.CanRewind, moving.Explanation);
        var recent = await RecordAsync(liveService, current, progress);
        Assert.True(!recent.ReachedEnd, "finishing a timed recording does not mark the stream ended");
        await VerifyAsync(recent, stream, 3, "s005.ts");
        Assert.True(head.FilePath != recent.FilePath && File.Exists(head.FilePath), "original preserved");
        Assert.Passed("current complete segment, exact first frame and 3 s media limit with fresh probe");

        stream.Requests.Clear();
        stream.IsEvent = true;
        stream.ReplaceFirst = true;
        var changed = await RecordAsync(service, fromStart, progress);
        Assert.True(changed.Outcome == RecordingOutcome.Interrupted && changed.FilePath == null &&
            changed.Message.Contains("原开播"), "changed EVENT opening rejected");
        stream.ReplaceFirst = false;
        height = 360;
        var stale = await RecordAsync(service, fromStart, progress);
        Assert.True(stale.FilePath == null && stale.Message.Contains("画质"), "no quality fallback");
        var mismatch = await RecordAsync(service, fromStart with { Format = stream.Info(360).Formats!.Single() }, progress);
        Partial(mismatch, "分辨率");
        height = 180;
        stream.Requests.Clear();
        stream.Ended = true;
        var ended = await service.CheckAsync(stream.Input, selection, default);
        Assert.True(!ended.CanStart && ended.Explanation.Contains("结束"), "reject ended playlist");
        stream.Ended = false;
        var missing = await new Recorder(probe, folder).CheckAsync(stream.Input, selection, default);
        Assert.True(!missing.CanStart && missing.Explanation.Contains("组件"), "reject missing media tools");
        Assert.Passed("expired opening, changed format, mismatched resolution, ENDLIST and missing tools");

        stream.FailMidstream = true;
        Partial(await RecordAsync(service, fromStart, progress), "不可用");
        stream.FailMidstream = false;
        stream.Requests.Clear();
        stream.KeepLive = true;
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        {
            var pending = service.RecordAsync(fromStart, progress, stop.Token);
            for (int i = 0; i < 150 && stream.Requests.Count < 6 && !pending.IsCompleted; i++)
                await Task.Delay(50);
            Assert.True(stream.Requests.Count >= 6, "received six segments");
            bool refused = false;
            try { await service.RecordAsync(fromStart, progress, default); }
            catch (InvalidOperationException) { refused = true; }
            Assert.True(refused, "refuse duplicate link while it is active");
            await Task.Delay(300);
            await stop.CancelAsync();
            var stopped = await pending.WaitAsync(TimeSpan.FromSeconds(18));
            await VerifyAsync(stopped, stream, 6, "s000.ts", RecordingOutcome.Stopped);
        }
        stream.KeepLive = false;
        Assert.Passed("retain partial media on network loss, refuse duplicate link, clean manual stop");

        stream.Requests.Clear();
        stream.Split = true;
        var split = fromStart with { Format = stream.Info().Formats!.Single() };
        var splitChoices = await service.CheckAsync(stream.Input, split.Format, default);
        var paired = await RecordAsync(service, split with { BeginningId = splitChoices.BeginningId }, progress);
        Assert.True(stream.Requests.Contains("a000.ts"), "separate audio fetched: " + paired.Message);
        await VerifyAsync(paired, stream, 12, "s000.ts");
        Assert.Passed("separate HLS audio over a per-user pipe and full track decode");

        stream.Requests.Clear();
        stream.Split = false;
        stream.Fragmented = true;
        var mp4 = fromStart with { Format = stream.Info().Formats!.Single(), Container = RecordingContainer.Mp4,
            Limit = TimeSpan.FromSeconds(4) };
        var available = await service.CheckAsync(stream.Input, mp4.Format, default);
        Assert.True(available.CanUseMp4 && available.CanRewind, available.Explanation);
        var fragment = await RecordAsync(service, mp4 with { BeginningId = available.BeginningId }, progress);
        Assert.Equal(RecordingOutcome.Completed, fragment.Outcome, fragment.Message);
        Assert.True(fragment.FilePath!.EndsWith(".mp4") && Math.Abs(fragment.Duration.TotalSeconds - 4) < 0.25,
            $"fragmented MP4 duration {fragment.Duration}");
        await stream.DecodeAsync(fragment.FilePath);
        await RecoveryChecks.RunAsync(root, stream, service.Recovery, head, fragment);
        Assert.Passed("fragmented HLS initialization, 4 s MP4 output and full audio/video decode");

        stream.Requests.Clear();
        stream.Fragmented = false;
        stream.Avc = true;
        stream.KeepLive = true;
        var avc = mp4 with { Format = stream.Info().Formats!.Single(), Limit = TimeSpan.FromSeconds(2) };
        var avcOptions = await service.CheckAsync(stream.Input, avc.Format, default);
        var converted = await RecordAsync(service, avc with { BeginningId = avcOptions.BeginningId }, progress);
        await VerifyAsync(converted, stream, 2, "v000.ts");
        stream.LateAudio = true;
        var lateOptions = await service.CheckAsync(stream.Input, avc.Format, default);
        var late = await RecordAsync(service, avc with
            { BeginningId = lateOptions.BeginningId, Limit = TimeSpan.FromSeconds(4) }, progress);
        await VerifyAsync(late, stream, 4, "d000.ts");
        Assert.Passed("late AAC in the second TS segment, MP4 header, duration and both tracks decoded");
        stream.LateAudio = false;
        stream.Flv = true;
        var flv = fromStart with { Format = stream.Info().Formats!.Single(), Start = StartPoint.Current };
        var flvOptions = await service.CheckAsync(stream.Input, flv.Format, default);
        Assert.True(flvOptions.CanStart && !flvOptions.CanRewind, flvOptions.Explanation);
        var direct = await RecordAsync(service, flv, progress);
        await VerifyAsync(direct, stream, 12, "v000.ts");
        Assert.Passed("H.264 with ADTS AAC from live TS to MP4, HTTP-FLV to MKV, duration and decode");
        if (tool != null)
        {
            await using var sample = new TestSignal(Path.Combine(tools, "test-signal.zip"));
            if (!LinkInput.TryCreate(sample.Link, out var input)) throw new InvalidOperationException();
            var info = await real.InspectAsync(input, default);
            Assert.Equal(ProbeState.Live, info.State, "built-in clock: " + info.Message);
            var format = info.Formats!.Single();
            var capabilities = await liveService.CheckAsync(input, format, default);
            Assert.True(capabilities.CanRewind && capabilities.CanUseMp4, "clock format: " + format.Label +
                " " + format.AudioCodec + " " + capabilities.Explanation);
            var clock = new RecordingRequest(input, "本机测试直播", format, folder, RecordingContainer.Mp4,
                StartPoint.Beginning, TimeSpan.FromSeconds(5), capabilities.BeginningId);
            var output = await RecordAsync(liveService, clock, progress);
            Assert.True(output.Playable && Math.Abs(output.Duration.TotalSeconds - 5) < 0.25, output.Message);
            await stream.DecodeAsync(output.FilePath!);
            Assert.Passed("bundled test signal with yt-dlp, real-time EVENT playlist, MP4 and decoding");
        }
    }

    private static async Task<RecordingResult> RecordAsync(IRecorder recorder, RecordingRequest request, Capture progress)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        return await recorder.RecordAsync(request, progress, timeout.Token).WaitAsync(TimeSpan.FromSeconds(65));
    }

    private static async Task VerifyAsync(RecordingResult result, RecordingOrigin origin,
        double seconds, string first, RecordingOutcome outcome = RecordingOutcome.Completed)
    {
        Assert.Equal(outcome, result.Outcome, $"{first} · {result.Duration} · {result.Bytes} bytes · {result.Message}");
        Assert.True(result.Playable && File.Exists(result.FilePath) && !result.FilePath.Contains(".part.") &&
            result.Bytes > 1000, "playable file");
        Assert.True(Math.Abs(result.Duration.TotalSeconds - seconds) < 0.25, "duration " + result.Duration);
        await origin.DecodeAsync(result.FilePath!);
        string expected = await origin.FirstFrameAsync(first);
        Assert.True(expected.StartsWith("MD5="), "first frame hash");
        Assert.Equal(expected, await origin.FirstFrameAsync(result.FilePath!), "pixel-exact recording start");
        using var exclusive = File.Open(result.FilePath!, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private static void Partial(RecordingResult result, string reason)
    {
        Assert.True(result.Outcome == RecordingOutcome.Interrupted && !result.Playable && result.Bytes > 0 &&
            result.FilePath!.Contains(".part.") && File.Exists(result.FilePath) && result.Message.Contains(reason),
            $"expected partial ({reason}): {result.Outcome} {result.Message}");
    }

    private static void Playlists()
    {
        var uri = new Uri("https://example.test/live/stream.m3u8");
        const string start = "#EXTM3U\n#EXT-X-PLAYLIST-TYPE:EVENT\n#EXT-X-MEDIA-SEQUENCE:0\n";
        var part = HlsPlaylist.Parse(uri, start + "#EXT-X-MAP:URI=\"init.mp4\",BYTERANGE=\"12@0\"\n" +
            "#EXT-X-PROGRAM-DATE-TIME:2026-01-01T00:00:00Z\n#EXTINF:1.5,\n#EXT-X-BYTERANGE:20@5\nx\n" +
            "#EXTINF:1.5,\n#EXT-X-BYTERANGE:40\nx\n");
        Assert.Equal(25L, part.Segments[1].Data.Offset, "implicit byte offset");
        Assert.Equal(12L, part.Segments[0].Init!.Length, "initialization byte count");
        Assert.Equal(1.5, (part.Segments[1].Time - part.Segments[0].Time)!.Value.TotalSeconds, "clock advancement");
        foreach (string bad in new[] { "#EXT-X-KEY:METHOD=AES-128,URI=\"key\"\n#EXTINF:1,\nx",
            "#EXTINF:1,\nfile:///C:/media", "#EXT-X-SKIP:SKIPPED-SEGMENTS=3", "#EXTINF:1,\n#EXT-X-BYTERANGE:8\nx" })
        {
            bool rejected = false;
            try { HlsPlaylist.Parse(uri, start + bad); }
            catch (RecordingException) { rejected = true; }
            Assert.True(rejected, "invalid or protected playlist");
        }
        Assert.Passed("HLS initialization, byte ranges, clocks and rejection of unsafe or encrypted sources");
    }

    private sealed class Capture : IProgress<RecordingProgress>
    {
        public ConcurrentQueue<RecordingProgress> Values { get; } = new();
        public void Report(RecordingProgress value) => Values.Enqueue(value);
    }
}
