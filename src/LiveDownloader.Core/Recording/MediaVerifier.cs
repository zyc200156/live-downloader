using System.Globalization;
using System.Text.Json;

namespace LiveDownloader.Core.Recording;

internal static class MediaVerifier
{
    public static async Task<TimeSpan> CheckAsync(MediaTools tools, string folder, string part, StreamFormat format)
    {
        string[] args =
        [
            "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", "matroska,webm,mov",
            "-show_entries", "format=duration:stream=codec_type,codec_name,width,height,start_time",
            "-of", "json", "-i", part
        ];
        using var process = MediaTools.Launch(tools.FFprobe, folder, args);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var registration = timeout.Token.Register(() => MediaTools.Kill(process));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await Task.WhenAll(stdout, stderr, process.WaitForExitAsync()).ConfigureAwait(false);
        if (process.ExitCode != 0 || timeout.IsCancellationRequested) throw Invalid();
        using var json = JsonDocument.Parse(await stdout.ConfigureAwait(false));
        var root = json.RootElement;
        if (!root.TryGetProperty("streams", out var tracks) || !root.TryGetProperty("format", out var media))
            throw Invalid();
        var video = tracks.EnumerateArray().FirstOrDefault(t => t.Text("codec_type") == "video");
        var audio = tracks.EnumerateArray().FirstOrDefault(t => t.Text("codec_type") == "audio");
        if (video.Text("codec_name") is null or "unknown" || audio.Text("codec_name") is null or "unknown" ||
            video.Number("width") is not > 0 || video.Number("height") is not > 0)
            throw Invalid();
        if (format.Height is { } expected && video.Number("height") != expected ||
            format.Width is { } width && video.Number("width") != width)
            throw new RecordingException("成片分辨率与所选画质不一致，请检查保留的片段。");
        if (Seconds(video, "start_time") is { } a && Seconds(audio, "start_time") is { } b && Math.Abs(a - b) > 2)
            throw new RecordingException("音视频起点相差较大，请检查保留的片段。");
        if (Seconds(media, "duration") is not { } duration || duration <= 0 || duration > TimeSpan.MaxValue.TotalSeconds)
            throw Invalid();
        return TimeSpan.FromSeconds(duration);
    }

    private static double? Seconds(JsonElement node, string name) =>
        double.TryParse(node.Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
            double.IsFinite(value) ? value : null;

    private static RecordingException Invalid() => new("未通过音视频流和时长校验，已保留原始片段。");
}
