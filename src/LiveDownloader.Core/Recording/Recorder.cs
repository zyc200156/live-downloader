namespace LiveDownloader.Core.Recording;

public sealed class Recorder(IStreamProbe probe, string toolsDirectory) : IRecorder
{
    private readonly RecordingResolver _resolver = new(probe);
    // Job state lives inside RunAsync. Only admission and removal share a lock.
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);

    public async Task<RecordingOptions> CheckAsync(LinkInput input, StreamFormat format, CancellationToken cancellation)
    {
        try
        {
            using var tools = await MediaTools.OpenAsync(toolsDirectory, cancellation).ConfigureAwait(false);
            var data = await _resolver.ResolveAsync(input, format, new(input), cancellation).ConfigureAwait(false);
            return RecordingResolver.Options(data);
        }
        catch (Exception ex) { return RecordingOptions.Unavailable(RecordingErrors.Describe(ex)); }
    }

    public async Task<RecordingResult> RecordAsync(RecordingRequest request,
        IProgress<RecordingProgress> progress, CancellationToken stop)
    {
        lock (_running)
        {
            if (_running.Count >= Preferences.MaxRecordings)
                throw new InvalidOperationException("已达到录制上限。");
            if (!_running.Add(request.Input.Key))
                throw new InvalidOperationException("此链接正在录制。");
        }
        try { return await RunAsync(request, progress, stop).ConfigureAwait(false); }
        finally { lock (_running) _running.Remove(request.Input.Key); }
    }

    private async Task<RecordingResult> RunAsync(RecordingRequest request,
        IProgress<RecordingProgress> progress, CancellationToken stop)
    {
        Guid id = Guid.NewGuid();
        DateTimeOffset started = DateTimeOffset.Now;
        TimeSpan duration = TimeSpan.Zero;
        string? saved = null;
        RecordingResult Result(RecordingOutcome outcome, string message)
        {
            long size = 0;
            try { if (saved != null) size = new FileInfo(saved).Length; }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
            return new(id, started, request.Title, request.Format.Label, saved, outcome, duration, size, message);
        }

        try
        {
            progress.Report(new(RecordingPhase.Checking, TimeSpan.Zero, 0));
            if (request.Limit is { } limit && (limit < TimeSpan.FromSeconds(1) || limit > RecordingRequest.MaxDuration))
                throw new RecordingException("限时时长应在 1 秒至 99 小时 59 分 59 秒之间。");
            if (!Preferences.IsLocalDirectory(request.DirectoryPath))
                throw new RecordingException("保存目录不可用，请重新选择。");

            using var tools = await MediaTools.OpenAsync(toolsDirectory, stop).ConfigureAwait(false);
            var source = new MediaSource(request.Input);
            var stream = await _resolver.ResolveAsync(request.Input, request.Format, source, stop).ConfigureAwait(false);
            var options = RecordingResolver.Options(stream);
            if (request.Start == StartPoint.Beginning &&
                (!options.CanRewind || options.BeginningId != request.BeginningId))
                throw new RecordingException("原开播片段已不可用，请重新选择起点。");
            if (request.Container == RecordingContainer.Mp4 && !options.CanUseMp4)
                throw new RecordingException("当前编码不适合 MP4，请改用 MKV。");

            stop.ThrowIfCancellationRequested();
            string ext = request.Container == RecordingContainer.Mp4 ? "mp4" : "mkv";
            string partial = $"Live-{id:N}.part.{ext}";
            string temporary = Path.Combine(request.DirectoryPath, partial);
            if (File.Exists(temporary)) throw new RecordingException("文件名已被占用，请重试。");
            started = DateTimeOffset.Now;
            var session = new MuxSession(source, stream, request, progress);
            string? issue;
            try { issue = await session.RunAsync(tools, partial, stop).ConfigureAwait(false); }
            finally
            {
                if (File.Exists(temporary))
                {
                    duration = session.Elapsed;
                    saved = temporary;
                    if (new FileInfo(temporary).Length == 0)
                    {
                        File.Delete(temporary);
                        saved = null;
                    }
                }
            }
            if (saved == null && stop.IsCancellationRequested)
                return Result(RecordingOutcome.Stopped, "在收到媒体数据之前停止，没有生成文件。");
            if (issue != null) throw new RecordingException(issue);
            if (saved == null) throw new RecordingException("直播源没有返回可保存的数据。");

            // Finalization must complete even after the user has requested a stop.
            duration = await MediaVerifier.CheckAsync(tools, request.DirectoryPath, partial, stream.Format)
                .ConfigureAwait(false);
            if (request.Limit is { } max && duration > max + TimeSpan.FromSeconds(2))
                throw new RecordingException("成片超过指定时长，请检查保留的片段。");

            string name = SafeTitle(request.Title);
            string final = Path.Combine(request.DirectoryPath,
                $"{started:yyyyMMdd-HHmmss}_{name}_{id.ToString("N")[..8]}.{ext}");
            File.Move(temporary, final, overwrite: false);
            saved = final;
            if (stop.IsCancellationRequested)
                return Result(RecordingOutcome.Stopped, "已按要求停止，成片已检查并保存。");
            bool timed = request.Limit is { } requested && duration >= requested - TimeSpan.FromMilliseconds(250);
            return Result(RecordingOutcome.Completed, timed ? "已达到指定时长。" : "直播流结束，成片已保存。")
                with { ReachedEnd = !timed };
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && saved == null)
        {
            return Result(RecordingOutcome.Stopped, "已在录制开始前取消。");
        }
        catch (Exception e)
        {
            return Result(RecordingOutcome.Interrupted, RecordingErrors.Describe(e));
        }
    }

    private static string SafeTitle(string title)
    {
        var clean = new string(title.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c))
            .Take(48).ToArray()).Trim().TrimEnd('.');
        if (clean.Length > 0 && char.IsHighSurrogate(clean[^1])) clean = clean[..^1];
        return clean.Length == 0 ? "Live" : clean;
    }
}

internal static class RecordingErrors
{
    public static string Describe(Exception error) => error switch
    {
        RecordingException known => known.Message,
        UnauthorizedAccessException => "没有写入权限，请选择其他保存目录。",
        OperationCanceledException or TimeoutException => "读取直播或处理文件超时，请检查网络和磁盘。",
        HttpRequestException => "无法读取直播流，请检查网络和链接有效期。",
        IOException => "读写中断，请检查网络、磁盘空间和目录权限。",
        _ => "本次录制无法完成，请重新解析或更换格式。"
    };
}
