using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LiveDownloader.Tests;

/// <summary>A loopback-only HLS origin. No segment is needed for metadata inspection.</summary>
internal sealed class LocalHls : IAsyncDisposable
{
    private const string Master = """
        #EXTM3U
        #EXT-X-VERSION:3
        #EXT-X-STREAM-INF:BANDWIDTH=4800000,RESOLUTION=1920x1080,FRAME-RATE=59.940,CODECS="avc1.64002a,mp4a.40.2"
        high.m3u8
        #EXT-X-STREAM-INF:BANDWIDTH=2200000,RESOLUTION=1280x720,FRAME-RATE=30.000,CODECS="avc1.64001f,mp4a.40.2"
        low.m3u8
        """;
    private const string Media = """
        #EXTM3U
        #EXT-X-VERSION:3
        #EXT-X-TARGETDURATION:6
        #EXT-X-MEDIA-SEQUENCE:99
        #EXTINF:6,
        sample99.ts
        #EXTINF:6,
        sample100.ts
        #EXTINF:6,
        sample101.ts
        """;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _server;
    public string BaseUrl => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
    public bool RequestedSegment { get; private set; }
    public TaskCompletionSource SlowRequest { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public LocalHls()
    {
        _listener.Start();
        _server = ServeAsync(_stop.Token);
    }

    private async Task ServeAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(token);
                try { await ReplyAsync(client.GetStream(), token); }
                catch (IOException) { /* Client closed a metadata probe. */ }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task ReplyAsync(NetworkStream stream, CancellationToken token)
    {
        using var input = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        string[] request = (await input.ReadLineAsync(token) ?? "").Split(' ');
        if (request.Length < 2) return;
        while ((await input.ReadLineAsync(token)) is { Length: > 0 }) { }
        string path = request[1].Split('?')[0];
        if (path == "/slow.m3u8")
        {
            SlowRequest.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
        RequestedSegment |= path.EndsWith(".ts", StringComparison.Ordinal);
        string content = (path == "/master.m3u8" ? Master : Media) + "\n";
        string body = request[0] == "HEAD" ? "" : content;
        string headers = $"HTTP/1.1 200 OK\r\nContent-Type: application/vnd.apple.mpegurl\r\n" +
            $"Content-Length: {content.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers + body), token);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _server;
        _stop.Dispose();
    }
}
