using System.Globalization;
using System.Text.Json;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

/// <summary>
/// A live fMP4 fragment may start between keyframes. Hold just the opening in RAM while
/// looking for the first usable video packet. The same producer then drains into FFmpeg.
/// </summary>
internal sealed class HlsOpening(MediaTools tools, string directory, LogChannel log) : Stream
{
    private const int MaxBytes = 8 * 1024 * 1024;
    private readonly TaskCompletionSource<double> _offset = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Stream> _input = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private MemoryStream? _buffer = new();
    private Stream? _destination;
    private int _segments;
    private double _seconds;

    public Task<double> Offset => _offset.Task;
    public void Connect(Stream destination) => _input.SetResult(destination);

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken token = default)
    {
        if (_buffer != null)
        {
            int count = Math.Min(data.Length, MaxBytes - (int)_buffer.Length);
            _buffer.Write(data.Span[..count]);
            if (_buffer.Length < MaxBytes) return;
            await InspectAsync(true, token).ConfigureAwait(false);
            data = data[count..];
        }
        if (!data.IsEmpty) await _destination!.WriteAsync(data, token).ConfigureAwait(false);
    }

    public Task SegmentAsync(double duration, bool last, CancellationToken token)
    {
        if (_buffer == null) return Task.CompletedTask;
        _seconds += duration;
        return InspectAsync(++_segments >= 4 || _seconds >= 6 || last, token);
    }

    private async Task InspectAsync(bool final, CancellationToken token)
    {
        var bytes = _buffer!.GetBuffer().AsMemory(0, (int)_buffer.Length);
        double? offset = await ProbeAsync(bytes, token).ConfigureAwait(false);
        if (offset == null && !final) return;
        // Large fragments or insufficient packet metadata still get the normal mux and final checks.
        _offset.TrySetResult(offset ?? 0);
        _destination = await _input.Task.WaitAsync(token).ConfigureAwait(false);
        await _destination.WriteAsync(bytes, token).ConfigureAwait(false);
        _buffer.Dispose();
        _buffer = null;
    }

    private async Task<double?> ProbeAsync(ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        string[] args =
        [
            "-v", "error", "-protocol_whitelist", "pipe", "-format_whitelist", "mov",
            "-analyzeduration", "3000000", "-probesize", "4194304", "-fflags", "+genpts",
            "-select_streams", "v:0", "-read_intervals", "%+#512", "-show_entries",
            "format=start_time:stream=time_base:packet=dts_time,flags", "-of", "json", "-i", "pipe:0"
        ];
        log.Command(Tool.FFprobe, args);
        using var process = MediaTools.Launch(tools.FFprobe, directory, args, input: true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        using var registration = timeout.Token.Register(() => MediaTools.Kill(process));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = DiagnosticReader.ReadAsync(process.StandardError, default, Tool.FFprobe);
        var input = process.StandardInput.BaseStream;
        try
        {
            await input.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
        }
        catch (IOException) { /* ffprobe can finish its packet budget before the end of the prefix. */ }
        finally { await input.DisposeAsync().ConfigureAwait(false); }
        await Task.WhenAll(stdout, stderr, process.WaitForExitAsync()).ConfigureAwait(false);
        log.Exit(Tool.FFprobe, process.ExitCode);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || timeout.IsCancellationRequested) return null;
        try
        {
            using var doc = JsonDocument.Parse(stdout.Result);
            return OffsetSeconds(doc.RootElement);
        }
        catch (JsonException) { return null; }
    }

    private static double? OffsetSeconds(JsonElement report)
    {
        const decimal MaxSeconds = long.MaxValue / 1_000_000m; // FFmpeg's signed microsecond timeline.
        static decimal? Seconds(string? value) => decimal.TryParse(value,
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out decimal seconds)
            && seconds is >= -MaxSeconds and <= MaxSeconds ? seconds : null;
        if (!report.TryGetProperty("format", out var format) || Seconds(format.Text("start_time")) is not { } start ||
            !report.TryGetProperty("packets", out var packets) || packets.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var packet in packets.EnumerateArray())
        {
            if (packet.Text("flags")?.StartsWith('K') != true) continue;
            if (Seconds(packet.Text("dts_time")) is not { } dts) return null;
            // Output -ss with stream copy compares decode timestamps. PTS can be several
            // frames later and discard the very keyframe we need. Allow one
            // microsecond for each printed timestamp.
            decimal lead = dts - VideoStart(report, start);
            return lead is > 0.1m and <= 15m ? (double)(lead - 0.000002m) : 0;
        }
        return null;
    }

    private static decimal VideoStart(JsonElement report, decimal start)
    {
        // The first AAC timestamp may fall between video ticks. FFmpeg rounds
        // the input shift on the video clock before comparing -ss in microseconds.
        // Match that rounding (including ties), keeping the earlier seek point.
        if (!report.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array ||
            streams.GetArrayLength() == 0 || streams[0].Text("time_base")?.Split('/') is not [var num, var den] ||
            !int.TryParse(num, NumberStyles.None, CultureInfo.InvariantCulture, out int numerator) || numerator <= 0 ||
            !int.TryParse(den, NumberStyles.None, CultureInfo.InvariantCulture, out int denominator) || denominator <= 0)
            return start;
        decimal ticks = Math.Round(start * denominator / numerator, MidpointRounding.AwayFromZero);
        return Math.Max(start, ticks * numerator / denominator);
    }

    public override async ValueTask DisposeAsync()
    {
        _offset.TrySetResult(0); // Producer stopped before a complete opening.
        _buffer?.Dispose();
        if (_destination != null) await _destination.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() { }
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
