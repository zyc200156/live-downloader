using System.Globalization;
using System.Text.Json;

namespace LiveDownloader.Core.Logging;

/// <summary>Project known fields instead of blacklisting secrets in free-form third-party text.</summary>
internal static class ToolOutput
{
    private const string Hidden = "[未识别的输出已隐藏]";

    private static readonly HashSet<string> SafeArguments = new(StringComparer.Ordinal)
    {
        "--ignore-config", "--no-plugin-dirs", "--no-js-runtimes", "--no-remote-components",
        "--no-cache-dir", "--no-playlist", "--playlist-end", "--flat-playlist", "--simulate",
        "--skip-download", "--dump-single-json", "--no-progress", "--socket-timeout", "--retries",
        "--extractor-retries", "--ignore-no-formats-error", "--encoding", "utf-8", "--batch-file", "-", "--proxy",
        "-hide_banner", "-loglevel", "error", "-nostdin", "-nostats", "-n", "-stats_period", "-progress",
        "pipe:1", "pipe:0", "-itsoffset", "-protocol_whitelist", "pipe", "file", "-format_whitelist",
        "mpegts,mov,flv,aac,mp3", "matroska,webm,mov", "-analyzeduration", "-probesize", "-fflags", "+genpts",
        "+genpts+discardcorrupt", "-i", "-map", "0:v:0", "1:a:0", "0:a:0", "-map_metadata", "-map_chapters",
        "-c", "copy", "-avoid_negative_ts", "make_zero", "-flush_packets", "-t", "-bsf:a", "aac_adtstoasc",
        "-movflags", "+frag_keyframe+delay_moov+default_base_moof", "-f", "mp4", "matroska", "-cluster_time_limit",
        "-shortest", "-shortest_buf_duration", "-ss", "-select_streams", "v:0", "-read_intervals", "%+#512", "mov",
        "format=start_time:stream=time_base:packet=dts_time,flags",
        "-v", "-show_entries", "format=duration:stream=codec_type,codec_name,width,height,start_time", "-of", "json"
    };

    public static string Arguments(IEnumerable<string> args) => string.Join(' ', args.Select(arg =>
        SafeArguments.Contains(arg) || Numeric(arg) ? arg :
        arg.Length == 0 ? "\"\"" : arg.StartsWith(@"\\.\pipe\", StringComparison.Ordinal) ? "[独立音轨管道]" :
        arg.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) ? "[本地文件].mkv" :
        arg.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? "[本地文件].mp4" : "[已隐藏]"));

    private static bool Numeric(string s) => s.Length is > 0 and <= 24 &&
        decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out _);

    public static string Progress(string line)
    {
        int equal = line.IndexOf('=');
        if (equal is < 1 or > 24 || line.Length > 80) return Hidden;
        string key = line[..equal];
        string value = line[(equal + 1)..].Trim();
        if (key == "progress" && value is "continue" or "end") return line;
        if (key is not ("frame" or "fps" or "stream_0_0_q" or "bitrate" or "total_size" or "out_time_us"
            or "out_time_ms" or "out_time" or "dup_frames" or "drop_frames" or "speed")) return Hidden;
        if (value == "N/A") return line;
        if (key == "out_time" && value.Count(c => c == ':') == 2 &&
            value.All(c => char.IsAsciiDigit(c) || c is ':' or '.' or '-')) return line;
        string number = key switch
        {
            "speed" when value.EndsWith('x') => value[..^1],
            "bitrate" when value.EndsWith("kbits/s", StringComparison.Ordinal) => value[..^7],
            _ => value
        };
        return Numeric(number.Trim()) ? $"{key}={value}" : Hidden;
    }

    public static string Json(Tool tool, string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Hidden;
            if (tool == Tool.YtDlp)
            {
                string? live = root.Text("live_status");
                return JsonSerializer.Serialize(new
                {
                    live_status = live is "is_live" or "not_live" or "is_upcoming" or "post_live" or "was_live" ? live : null,
                    is_live = root.TryGetProperty("is_live", out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? (bool?)flag.GetBoolean() : null,
                    width = root.Number("width"), height = root.Number("height"), fps = root.Number("fps"),
                    format_count = root.TryGetProperty("formats", out var list) && list.ValueKind == JsonValueKind.Array
                        ? list.GetArrayLength() : 0
                });
            }

            if (!root.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array) return Hidden;
            return JsonSerializer.Serialize(new
            {
                streams = streams.EnumerateArray().Select(t => new
                {
                    codec_type = t.Text("codec_type") switch { "video" => "video", "audio" => "audio", _ => "other" },
                    codec_name = Codec(t.Text("codec_name")), width = t.Number("width"), height = t.Number("height"),
                    start_time = Number(t.Text("start_time"))
                }),
                duration = root.TryGetProperty("format", out var format) ? Number(format.Text("duration")) : null
            });
        }
        catch (JsonException) { return Hidden; }
    }

    private static string? Number(string? value) => value != null && Numeric(value) ? value : null;
    private static string? Codec(string? name) => name is "h264" or "hevc" or "av1" or "mpeg4" or "vp8"
        or "vp9" or "aac" or "mp3" or "opus" or "vorbis" or "ac3" or "eac3" or "mp2" or "mpeg2video" ? name : null;

    private static readonly (string Pattern, string Label)[] KnownErrors =
    [
        ("Reading URLs from STDIN", "Reading URLs from STDIN · 从标准输入读取链接"),
        ("No space left", "No space left on device · 磁盘空间不足"),
        ("Permission denied", "Permission denied · 目录不可写"),
        ("matches no streams", "Stream map matches no streams · 缺少音视频轨道"),
        ("not currently supported", "Codec not supported · 封装不兼容"),
        ("Invalid data found", "Invalid data · 无效的媒体数据"),
        ("premature", "Unexpected end of input · 输入提前结束"),
        ("broken pipe", "Broken pipe · 媒体管道关闭"),
        ("timed out", "Timeout · 连接超时"),
        ("timeout", "Timeout · 连接超时"),
        ("connection refused", "Connection refused · 连接被拒绝"),
        ("connection reset", "Connection reset · 连接中断"),
        ("certificate verify failed", "TLS certificate error · 证书校验失败"),
        ("unsupported url", "Unsupported URL · 不支持的链接"),
        ("not currently live", "Stream offline · 未开播"),
        ("no video formats", "No video formats · 没有可用画质"),
        ("login required", "Login required · 需要登录"),
        ("sign in", "Login required · 需要登录"),
        ("generic information extractor", "Using generic information extractor · 通用解析器")
    ];

    public static string Diagnostic(string line)
    {
        foreach (var (pattern, label) in KnownErrors)
            if (line.Contains(pattern, StringComparison.OrdinalIgnoreCase)) return label;
        foreach (int code in new[] { 400, 401, 403, 404, 408, 410, 429, 500, 502, 503, 504 })
            if (line.Contains($"HTTP Error {code}", StringComparison.OrdinalIgnoreCase)) return $"HTTP {code}";
        return Hidden;
    }
}
