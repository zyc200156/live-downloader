using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

/// <summary>Self-generated picture and tone. This origin only serves local test fixtures.</summary>
internal sealed class RecordingOrigin : IAsyncDisposable
{
    private readonly LocalHls _server;
    private readonly string _folder;
    private readonly string _ffmpeg;
    public LinkInput Input { get; }
    public bool IsEvent { get; set; } = true;
    public bool Fragmented { get; set; }
    public bool Avc { get; set; }
    public bool LateAudio { get; set; }
    public bool Flv { get; set; }
    public bool Split { get; set; }
    public bool KeepLive { get; set; }
    public bool ReplaceFirst { get; set; }
    public bool FailMidstream { get; set; }
    public bool Ended { get; set; }
    public Func<string, byte[], LocalHls.Reply>? Intercept { set => _server.Intercept = value; }
    public int InitialCount { get; set; } = 6;
    private int _totalCount = 12;
    public ConcurrentQueue<string> Requests { get; } = new();

    public RecordingOrigin(string root, string tools)
    {
        _ffmpeg = Path.GetFullPath(Path.Combine(tools, "ffmpeg.exe"));
        _folder = Directory.CreateDirectory(Path.Combine(root, "测试 signals")).FullName;
        _server = new LocalHls(Respond);
        if (!LinkInput.TryCreate(_server.BaseUrl + "/master.m3u8?token=private-test", out var link))
            throw new InvalidOperationException();
        Input = link;
    }

    public async Task PrepareAsync()
    {
        string[] sources = ["-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000", "-t", "12"];
        string[] parameters = ["-q:v", "6", "-g", "25", "-bf", "0", "-sc_threshold", "1000000000",
            "-c:a", "aac", "-b:a", "96k", "-f", "hls", "-hls_time", "1", "-hls_list_size", "0"];
        await RunAsync([.. sources, "-c:v", "mpeg2video", .. parameters, "-hls_segment_filename",
            "s%03d.ts", "ts.m3u8"]);
        await RunAsync([.. sources, "-c:v", "mpeg4", .. parameters, "-hls_segment_type", "fmp4",
            "-hls_fmp4_init_filename", "init.mp4", "-hls_segment_filename", "m%03d.m4s", "mp4.m3u8"]);
        await RunAsync(["-i", "ts.m3u8", "-vn", "-c:a", "copy", "-f", "hls", "-hls_time", "1",
            "-hls_list_size", "0", "-hls_segment_filename", "a%03d.ts", "audio.m3u8"]);

        // One original solid mint 320x180 intra frame (color=c=0x00d8ab:s=320x180:r=25,
        // libx264 keyint=1:bframes=0, SEI removed). No external encoder or sample download in CI.
        byte[] frame = Convert.FromBase64String(
            "AAAAAWdkEAysuCgz8+AiAAADAAIAAAMAZAgAAAABaO4PLIsAAAFliIQEv/7oyfzLHqUtN5DmIgO1pxzCPR0w6vUco+Q2jEXlEQwABgIooSPDbIiL1TsDkAAAImD/ji2UyWbxpcE=");
        await File.WriteAllBytesAsync(Path.Combine(_folder, "color.h264"),
            Enumerable.Repeat(frame, 300).SelectMany(bytes => bytes).ToArray());
        await RunAsync(["-fflags", "+genpts", "-r", "25", "-f", "h264", "-i", "color.h264",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000", "-t", "12", "-c:v", "copy",
            "-c:a", "aac", "-b:a", "96k", "-f", "hls", "-hls_time", "1", "-hls_list_size", "0",
            "-hls_segment_filename", "v%03d.ts", "avc.m3u8"]);
        await RunAsync(["-i", "avc.m3u8", "-c", "copy", "-f", "flv", "test.flv"]);
        // Keep the first segment video-only. A 1.5 s probe misses the AAC sample rate.
        await RunAsync(["-i", "test.flv", "-itsoffset", "1.72", "-i", "test.flv", "-map", "0:v", "-map", "1:a",
            "-c", "copy", "-max_interleave_delta", "0", "-f", "hls", "-hls_time", "1", "-hls_list_size", "0",
            "-hls_segment_filename", "d%03d.ts", "delayed.m3u8"]);
    }

    public async Task PrepareMovingFragmentsAsync(bool earlyVideoEnd, bool reordered = false)
    {
        // One-second fragments, a keyframe every two seconds. Segment 5 needs the
        // next keyframe. In the early-end case only audio remains after 14 s.
        Fragmented = true;
        _totalCount = earlyVideoEnd ? 14 : 18;
        // With B-frames, start the AAC clock between adjacent 1/15360 s video ticks.
        int fps = reordered ? 30 : 25;
        await RunAsync(["-f", "lavfi", "-i", $"testsrc2=size=320x180:rate={fps}:duration={_totalCount}",
            "-itsoffset", reordered ? "-0.016" : "0",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=18",
            "-c:v", "mpeg4", "-q:v", "6", "-sc_threshold", "1000000000", "-g", $"{fps * 2}", "-bf", reordered ? "2" : "0",
            "-c:a", "aac", "-b:a", "96k", "-f", "hls", "-hls_time", "1", "-hls_flags", "split_by_time",
            "-hls_list_size", "0", "-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4",
            "-hls_segment_filename", "m%03d.m4s", "moving.m3u8"]);
    }

    public async Task PrepareFragmentedAvcAsync()
    {
        await RunAsync(["-i", "test.flv", "-c", "copy", "-f", "hls", "-hls_time", "1", "-hls_list_size", "0",
            "-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4", "-hls_segment_filename",
            "m%03d.m4s", "avc-fragmented.m3u8"]);
    }

    public StreamInfo Info(int height = 180)
    {
        const string manifest = "http://example.test/source";
        var video = new
        {
            format_id = "main", manifest_url = manifest, protocol = Flv ? "http" : "m3u8_native",
            ext = Flv ? "flv" : "mp4", url = _server.BaseUrl + (Flv ? "/test.flv" : "/media.m3u8"),
            width = 320, height, fps = 25, vcodec = Avc || Flv ? "avc1.64001f" : Fragmented ? "mp4v.20.9" : "mpeg2video",
            acodec = Split ? "none" : "aac"
        };
        List<object> formats = [video];
        if (Split) formats.Add(new
        {
            format_id = "sound", manifest_url = manifest, protocol = "m3u8_native",
            url = _server.BaseUrl + "/sound.m3u8", vcodec = "none", acodec = "aac"
        });
        return ProbeReader.Read(JsonSerializer.Serialize(new { is_live = true, formats }), "", 0);
    }

    public Task<string> MediaHashAsync(string file) =>
        RunAsync(["-xerror", "-i", file, "-map", "0:v", "-map", "0:a", "-f", "md5", "pipe:1"]);

    public Task<string> FirstFrameAsync(string file) =>
        RunAsync(["-i", file, "-an", "-frames:v", "1", "-f", "md5", "pipe:1"]);

    public Task<string> DecodeAsync(string file) =>
        RunAsync(["-xerror", "-i", file, "-map", "0:v", "-map", "0:a", "-f", "null", "-"]);

    private async Task<string> RunAsync(string[] arguments)
    {
        using var process = MediaTools.Launch(_ffmpeg, _folder, ["-v", "error", "-y", .. arguments]);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25)); }
        finally { MediaTools.Kill(process); }
        Assert.Equal(0, process.ExitCode, "test media: " + await error);
        return (await output).Trim();
    }

    private byte[]? Respond(string path)
    {
        if (path == "/master.m3u8")
            return Encoding.ASCII.GetBytes("#EXTM3U\n#EXT-X-VERSION:3\n" +
                "#EXT-X-STREAM-INF:BANDWIDTH=950000,RESOLUTION=320x180,FRAME-RATE=25\nmedia.m3u8\n");
        if (path is "/media.m3u8" or "/sound.m3u8")
        {
            bool sound = path == "/sound.m3u8";
            string key = sound ? "a" : LateAudio ? "d" : Avc ? "v" : Fragmented ? "m" : "s";
            bool advanced = Requests.Any(x => x.StartsWith(key, StringComparison.Ordinal));
            int count = advanced && !KeepLive ? _totalCount : InitialCount;
            var body = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:1\n#EXT-X-MEDIA-SEQUENCE:0\n");
            if (IsEvent) body.AppendLine("#EXT-X-PLAYLIST-TYPE:EVENT");
            if (Fragmented && !sound) body.AppendLine("#EXT-X-MAP:URI=\"init.mp4\"");
            for (int i = 0; i < count; i++)
            {
                string file = key + i.ToString("000") + (key == "m" ? ".m4s" : ".ts");
                body.AppendLine("#EXTINF:1,").AppendLine(ReplaceFirst && i == 0 ? "replaced.ts" : file);
            }
            if (Ended || advanced && !KeepLive) body.AppendLine("#EXT-X-ENDLIST");
            return Encoding.ASCII.GetBytes(body.ToString());
        }
        string name = path.TrimStart('/');
        if (name != Path.GetFileName(name) || !File.Exists(Path.Combine(_folder, name))) return null;
        Requests.Enqueue(name);
        if (FailMidstream && name == "s006.ts") return null;
        return File.ReadAllBytes(Path.Combine(_folder, name));
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();
}
