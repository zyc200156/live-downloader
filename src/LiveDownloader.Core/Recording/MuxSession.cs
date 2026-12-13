using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

/// <summary>One FFmpeg process. Video goes to standard input. A separate audio track uses a per-user pipe.</summary>
internal sealed class MuxSession(MediaSource source, ResolvedStream stream, RecordingRequest request,
    IProgress<RecordingProgress> progress)
{
    private readonly TaskCompletionSource<string> _failure = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TimeSpan _elapsed;
    private long _bytes;
    private TimeSpan _nextReport;
    private readonly Lock _progressGate = new();
    private int _retrying;
    private int _attempt;
    public TimeSpan Elapsed => _elapsed;
    public bool CheckVideoStart { get; private set; }

    private void Report(int? retry = null)
    {
        lock (_progressGate)
        {
            if (retry == 1) _retrying++;
            if (retry == 0) _retrying--;
            if (retry is > 0) _attempt = retry.Value;
            progress.Report(_retrying > 0 ? new(RecordingPhase.Reconnecting, _elapsed, _bytes, _attempt) :
                new(RecordingPhase.Recording, _elapsed, _bytes));
        }
    }

    public async Task<string?> RunAsync(MediaTools tools, string output, CancellationToken stop)
    {
        source.Retry.Changed = attempt => Report(attempt);
        var positions = RecordingResolver.Positions(stream, request.Start);
        string pipeName = "LiveDownloader-" + Guid.NewGuid().ToString("N");
        using var audioChannel = stream.Media.Audio == null ? null :
            new NamedPipeServerStream(pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 0, 262144);

        using var feeds = CancellationTokenSource.CreateLinkedTokenSource(stop);
        HlsOpening? opening = null;
        Task? priming = null;
        try
        {
            double skip = 0;
            if (audioChannel == null && stream.Video?.Segments[positions.Video].Init != null)
            {
                progress.Report(new(RecordingPhase.Connecting, TimeSpan.Zero, 0));
                CheckVideoStart = true;
                opening = new HlsOpening(tools, request.DirectoryPath, request.Log);
                priming = FeedAsync(opening, stream.Media.Video, stream.Video, positions.Video, feeds.Token);
                skip = await opening.Offset.WaitAsync(stop).ConfigureAwait(false);
                if (_failure.Task.IsCompletedSuccessfully) return _failure.Task.Result;
                if (skip > 0)
                    request.Log.Write(LogLevel.INFO, $"HLS 从首个关键帧开始，跳过约 {skip:0.###} 秒前导数据");
            }
            return await MuxAsync(skip).ConfigureAwait(false);
        }
        finally
        {
            await feeds.CancelAsync().ConfigureAwait(false);
            if (priming != null) await priming.ConfigureAwait(false);
        }

        async Task<string?> MuxAsync(double skip)
        {
            var args = Arguments(output, pipeName, positions.Offset, skip, opening != null);
            stop.ThrowIfCancellationRequested();
            request.Log.Command(Tool.FFmpeg, args);
            using var process = MediaTools.Launch(tools.FFmpeg, request.DirectoryPath, args, input: true);
            if (opening == null) progress.Report(new(RecordingPhase.Connecting, TimeSpan.Zero, 0));
            try
            {
                var monitoring = ReadProgressAsync(process.StandardOutput);
                var diagnostic = MediaTools.ReadDiagnosticAsync(process.StandardError, request.Log);
                var exited = process.WaitForExitAsync();
                opening?.Connect(process.StandardInput.BaseStream);
                var video = priming ?? FeedAsync(process.StandardInput.BaseStream, stream.Media.Video, stream.Video,
                    positions.Video, feeds.Token);
                var audio = audioChannel == null ? Task.CompletedTask :
                    FeedAsync(audioChannel, stream.Media.Audio!, stream.Audio, positions.Audio, feeds.Token);
                var finished = Task.WhenAll(video, audio);
                var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var stopRegistration = stop.Register(() => stopped.TrySetResult());

                await Task.WhenAny(exited, finished, _failure.Task, stopped.Task).ConfigureAwait(false);
                // EOF closes each input. Let FFmpeg write its trailer before considering a forced exit.
                await feeds.CancelAsync().ConfigureAwait(false);
                bool forced = false;
                try { await exited.WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false); }
                catch (TimeoutException) { forced = true; MediaTools.Kill(process); }

                await Task.WhenAll(finished, monitoring, diagnostic, exited).WaitAsync(TimeSpan.FromSeconds(8))
                    .ConfigureAwait(false);
                request.Log.Exit(Tool.FFmpeg, process.ExitCode);
                progress.Report(new(RecordingPhase.Finalizing, _elapsed, _bytes));
                if (forced) return "封装超时，已保留录制片段。";
                if (process.ExitCode != 0)
                    return diagnostic.Result is "磁盘空间不足。" or "保存目录不可写。" || !_failure.Task.IsCompletedSuccessfully
                        ? diagnostic.Result : _failure.Task.Result;
                // A successful timed run closes the pipes before a producer's last write.
                if (request.Limit is { } limit && _elapsed >= limit - TimeSpan.FromMilliseconds(250)) return null;
                return _failure.Task.IsCompletedSuccessfully ? _failure.Task.Result : null;
            }
            finally
            {
                MediaTools.Kill(process);
            }
        }
    }

    private async Task FeedAsync(Stream destination, MediaTrack track, HlsPlaylist? playlist, int start, CancellationToken token)
    {
        try
        {
            if (destination is NamedPipeServerStream pipe)
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
            if (playlist == null)
                await source.CopyAsync(track, new(track.Address), destination, token).ConfigureAwait(false);
            else
                await new HlsFeeder(source, track, playlist, start).CopyAsync(destination, token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested)
                _failure.TrySetResult(RecordingErrors.Describe(e));
        }
        finally
        {
            try { await destination.DisposeAsync().ConfigureAwait(false); }
            catch (IOException) { /* FFmpeg may have stopped at its duration limit. */ }
        }
    }

    private string[] Arguments(string output, string name, double audioOffset, double skip, bool fragmented)
    {
        List<string> args =
        [
            "-hide_banner", "-loglevel", "error", "-nostdin", "-nostats", "-n",
            "-stats_period", "0.4", "-progress", "pipe:1"
        ];
        void Input(string path, string protocol, double delay)
        {
            if (delay > 0.001) args.AddRange(["-itsoffset", delay.ToString("0.######", CultureInfo.InvariantCulture)]);
            // The first TS segment can carry only video. Allow the next segment's AAC header
            // to arrive before opening the muxer, still within a bounded byte budget.
            args.AddRange([
                "-protocol_whitelist", protocol, "-format_whitelist", "mpegts,mov,flv,aac,mp3",
                "-analyzeduration", "3000000", "-probesize", "4194304", "-fflags", "+genpts",
                "-i", path
            ]);
        }

        Input("pipe:0", "pipe", -audioOffset);
        if (stream.Media.Audio != null) Input(@"\\.\pipe\" + name, "file", audioOffset);
        args.AddRange(["-map", "0:v:0", "-map", stream.Media.Audio != null ? "1:a:0" : "0:a:0",
            "-map_metadata", "-1", "-c", "copy", "-avoid_negative_ts", "make_zero", "-flush_packets", "1"]);
        if (fragmented)
        {
            if (skip > 0) args.AddRange(["-ss", skip.ToString("0.######", CultureInfo.InvariantCulture)]);
            args.AddRange(["-shortest", "-shortest_buf_duration", "4"]);
        }
        if (request.Limit is { } duration)
            args.AddRange(["-t", duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)]);
        if (request.Container == RecordingContainer.Mp4)
        {
            // HLS transport streams carry ADTS frames. Delay the movie header until the
            // filter has delivered the AudioSpecificConfig and the actual track offsets.
            if (stream.Format.AudioCodec == "AAC") args.AddRange(["-bsf:a", "aac_adtstoasc"]);
            args.AddRange(["-movflags", "+frag_keyframe+delay_moov+default_base_moof", "-f", "mp4"]);
        }
        else
            args.AddRange(["-cluster_time_limit", "1000", "-f", "matroska"]);
        args.Add(output);
        return [.. args];
    }

    private async Task ReadProgressAsync(StreamReader reader)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            request.Log.Output(Tool.FFmpeg, line);
            int equal = line.IndexOf('=');
            if (equal < 0) continue;
            string key = line[..equal];
            if (key == "progress")
            {
                if (_elapsed >= _nextReport || line == "progress=end")
                {
                    request.Log.Progress(_elapsed, _bytes);
                    _nextReport = _elapsed + TimeSpan.FromSeconds(10);
                }
                Report();
                continue;
            }
            if (!long.TryParse(line.AsSpan(equal + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) || n < 0)
                continue;
            if (key == "out_time_us" && n <= TimeSpan.MaxValue.Ticks / 10)
                _elapsed = TimeSpan.FromTicks(n * 10);
            if (key == "total_size") _bytes = n;
        }
    }
}
