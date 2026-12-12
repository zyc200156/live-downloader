using LiveDownloader.Core;

namespace LiveDownloader.Tests;

internal static class ToolChecks
{
    public static async Task RunAsync(string folder, string? tool)
    {
        string missing = Path.Combine(folder, "missing.exe");
        var link = Url("https://demo.example/test");
        var absent = await new YtDlpProbe(missing).InspectAsync(link, default);
        Assert.Equal(ProbeState.ToolUnavailable, absent.State, "missing executable");
        await File.WriteAllTextAsync(missing, "This file must never run");
        var corrupt = await new YtDlpProbe(missing).InspectAsync(link, default);
        Assert.Equal(ProbeState.ToolUnavailable, corrupt.State, "wrong SHA-256");
        Assert.Passed("missing or modified parser is rejected");

        if (tool == null) return;
        var probe = new YtDlpProbe(tool);
        await using var origin = new LocalHls();
        var master = Url(origin.BaseUrl + "/master.m3u8?token=private-test-value");
        var result = await probe.InspectAsync(master, default);
        Assert.Equal(ProbeState.Live, result.State, "local HLS status: " + result.Message);
        Assert.Equal(2, result.Formats!.Count, "two HLS variants");
        Assert.Equal(1080, result.Formats[0].Height, "HLS height");
        Assert.Equal(59.94, result.Formats[0].Fps, "fractional FPS");
        Assert.Equal(720, result.Formats[1].Height, "HLS fallback");
        Assert.True(!origin.RequestedSegment, "unexpected media segment request");
        Assert.Passed($"real yt-dlp {YtDlpProbe.Version} reads HLS metadata without fetching media");

        var timeout = new YtDlpProbe(tool, TimeSpan.FromMilliseconds(200));
        var slow = Url(origin.BaseUrl + "/slow.m3u8");
        Assert.Equal(ProbeState.TimedOut, (await timeout.InspectAsync(slow, default)).State, "tool timeout");
        using var cancel = new CancellationTokenSource();
        var pending = probe.InspectAsync(slow, cancel.Token);
        await origin.SlowRequest.Task.WaitAsync(TimeSpan.FromSeconds(35));
        await cancel.CancelAsync();
        var cancelled = await pending.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(ProbeState.Cancelled, cancelled.State, "cancel running process");
        Assert.Passed("real parser timeout and in-flight process cancellation");
    }

    private static LinkInput Url(string value)
    {
        if (!LinkInput.TryCreate(value, out var input)) throw new ArgumentException("Bad test URL");
        return input;
    }
}
