using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

public sealed record RecoveryResult(RecordingResult? Recording, string Message);

/// <summary>Remux a single, user-selected interrupted recording. Never modify the source.</summary>
public sealed class FragmentRecovery(string toolsDirectory)
{
    public async Task<RecoveryResult> RecoverAsync(RecordingResult entry, string directory, LogChannel log,
        CancellationToken token)
    {
        Guid id = Guid.NewGuid();
        var started = DateTimeOffset.Now;
        string? staging = null;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!entry.Recoverable || entry.FilePath is not { } input ||
                !Preferences.IsLocalDirectory(Path.GetDirectoryName(input)) || !File.Exists(input) ||
                File.GetAttributes(input).HasFlag(FileAttributes.ReparsePoint))
                throw new RecordingException("找不到原始片段，请检查历史中的位置和文件名。");
            if (!Preferences.IsLocalDirectory(directory)) throw new RecordingException("请重新选择可访问的本地保存目录。");
            using var original = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (original.Length == 0) throw new RecordingException("原始片段为空，没有可恢复的媒体数据。");

            using var tools = await MediaTools.OpenAsync(toolsDirectory, token).ConfigureAwait(false);
            string name = $"Recovery-{id:N}.partial.mkv";
            string target = Path.Combine(directory, name);
            if (File.Exists(target)) throw new RecordingException("临时文件名冲突，请重试。");
            string[] args =
            [
                "-hide_banner", "-loglevel", "error", "-nostdin", "-nostats", "-n",
                "-protocol_whitelist", "file", "-format_whitelist", "matroska,webm,mov",
                "-fflags", "+genpts+discardcorrupt", "-i", input,
                "-map", "0:v:0", "-map", "0:a:0", "-map_metadata", "-1", "-map_chapters", "-1",
                "-c", "copy", "-avoid_negative_ts", "make_zero", "-f", "matroska", name
            ];
            log.Write(LogLevel.INFO, "开始恢复片段，另存为 MKV");
            log.Command(Tool.FFmpeg, args);
            using var process = MediaTools.Launch(tools.FFmpeg, directory, args);
            staging = target;
            using var cancel = token.Register(() => MediaTools.Kill(process));
            var diagnostic = MediaTools.ReadDiagnosticAsync(process.StandardError, log);
            await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null), diagnostic,
                process.WaitForExitAsync()).ConfigureAwait(false);
            log.Exit(Tool.FFmpeg, process.ExitCode);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new RecordingException(diagnostic.Result is "磁盘空间不足。" or "保存目录不可写。" ? diagnostic.Result :
                    "未能恢复完整的音视频轨道，原始片段已保留。");

            var duration = await MediaVerifier.CheckAsync(tools, directory, name, null, log).ConfigureAwait(false);
            long bytes = new FileInfo(target).Length;
            string output = Path.Combine(directory, $"Recovered-{started:yyyyMMdd-HHmmss}-{id:N}.mkv");
            token.ThrowIfCancellationRequested();
            File.Move(target, output, overwrite: false);
            staging = null;
            log.Write(LogLevel.OK, $"片段恢复完成  ·  {duration.TotalSeconds:0.###} 秒  ·  {bytes} B");
            var result = new RecordingResult(id, started, entry.Title, entry.Quality, output, RecordingOutcome.Recovered,
                duration, bytes, "已另存可读取的音视频，原始片段保留。缺失或损坏的内容可能无法还原。");
            return new(result, "恢复完成，已另存为 MKV。原始片段保留。");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            log.Write(LogLevel.INFO, "已取消片段恢复");
            return new(null, "已取消恢复，原始片段保留。");
        }
        catch (Exception ex)
        {
            log.Write(LogLevel.ERROR, "片段恢复失败，原始片段保留");
            return new(null, ex is IOException io && (io.HResult & 0xffff) is 32 or 33
                ? "原始片段正在使用，请等待写入完成后再试。" : RecordingErrors.Describe(ex));
        }
        finally
        {
            if (staging != null)
            {
                try { File.Delete(staging); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Write(LogLevel.WARN, "未能移除恢复临时文件，请检查保存目录。");
                }
            }
        }
    }
}
