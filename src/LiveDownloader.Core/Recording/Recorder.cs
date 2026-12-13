using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

public sealed class Recorder(IStreamProbe probe, string toolsDirectory) : IRecorder
{
    private readonly RecordingResolver _resolver = new(probe);
    internal HttpClient? MediaClient { get; init; }
    private readonly YtDlpProbe? _parser = probe as YtDlpProbe;
    public FragmentRecovery Recovery { get; } = new(toolsDirectory);
    // Job state lives inside RunAsync. Only admission and removal share a lock.
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);

    public Task<RecordingOptions> CheckAsync(LinkInput input, StreamFormat format, CancellationToken cancellation) =>
        CheckAsync(input, format, cancellation, default);

    public async Task<RecordingOptions> CheckAsync(LinkInput input, StreamFormat format, CancellationToken cancellation,
        LogChannel log)
    {
        try
        {
            using var activity = _parser?.Installation.EnterUse();
            using var tools = await MediaTools.OpenAsync(toolsDirectory, cancellation).ConfigureAwait(false);
            var data = await _resolver.ResolveAsync(input, format, new(input, log, client: MediaClient), cancellation).ConfigureAwait(false);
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
        try
        {
            request.Log.Write(LogLevel.INFO, request.Start == StartPoint.Beginning ? "从头开始录制" : "从当前开始录制");
            var result = await RunAsync(request, progress, stop).ConfigureAwait(false);
            bool failed = result.Outcome == RecordingOutcome.Interrupted;
            string reason = failed ? "  ·  " + RecordingErrors.Category(result.Message) : "";
            request.Log.Write(failed ? LogLevel.ERROR : LogLevel.OK,
                $"{result.Status}  ·  {result.Duration.TotalSeconds:0.###} 秒  ·  {result.Bytes} B{reason}");
            return result;
        }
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

            using var activity = _parser?.Installation.EnterUse();
            using var tools = await MediaTools.OpenAsync(toolsDirectory, stop).ConfigureAwait(false);
            var source = new MediaSource(request.Input, request.Log, request.RetryOnDisconnect, MediaClient);
            source.Retry.Changed = attempt => progress.Report(new(attempt > 0 ? RecordingPhase.Reconnecting :
                RecordingPhase.Checking, TimeSpan.Zero, 0, attempt));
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
            request.Checkpoint?.Invoke(new(id, started, request.Title, request.Format.Label, temporary,
                RecordingOutcome.Interrupted, TimeSpan.Zero, 0, "上次程序退出时未完成收尾，可尝试恢复已录下的片段。"));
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
            duration = await MediaVerifier.CheckAsync(tools, request.DirectoryPath, partial, stream.Format, request.Log,
                session.CheckVideoStart).ConfigureAwait(false);
            if (request.Limit is { } max && duration > max + TimeSpan.FromSeconds(2))
                throw new RecordingException("成片超过指定时长，请检查保留的片段。");

            string final = FinalPath(temporary, started, request.Title, id);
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

    internal static string FinalPath(string part, DateTimeOffset started, string title, Guid id) =>
        Path.Combine(Path.GetDirectoryName(part)!,
            $"{started:yyyyMMdd-HHmmss}_{SafeTitle(title)}_{id.ToString("N")[..8]}{Path.GetExtension(part)}");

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
        IOException io when IsDiskFull(io) => "磁盘空间不足，请清理空间或更换保存目录。",
        IOException => "读写中断，请检查网络、磁盘空间和目录权限。",
        _ => "本次录制无法完成，请重新解析或更换格式。"
    };

    // Include the fault category without forwarding potentially untrusted provider diagnostics.
    public static string Category(string message) => message switch
    {
        _ when message.Contains("授权") || message.Contains("账号") => "请检查站点授权",
        _ when message.Contains("空间不足") => "磁盘空间不足",
        _ when message.Contains("目录") || message.Contains("写入") => "目录或写入异常",
        _ when message.Contains("访问被拒绝") || message.Contains("失效") => "媒体访问失效",
        _ when message.Contains("网络") || message.Contains("重试") || message.Contains("超时") => "网络或读取中断",
        _ when message.Contains("续传") || message.Contains("分片") || message.Contains("切换") => "无法确认媒体连续性",
        _ when message.Contains("画质") || message.Contains("音轨") => "画质或音轨发生变化",
        _ when message.Contains("组件") => "录制组件不可用",
        _ when message.Contains("校验") || message.Contains("封装") => "封装或成片校验失败",
        _ => "请在录制历史中查看详情"
    };

    public static bool IsDiskFull(IOException ex) => (ex.HResult & 0xffff) is 39 or 112;
}
