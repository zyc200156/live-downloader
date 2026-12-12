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
    public Action<string>? HeaderReceived { get; set; }
    public Func<string, byte[], Reply>? Intercept { get; set; }
    internal sealed record Reply(byte[] Body, string Status = "200 OK", int? Announced = null, string Headers = "");
    public TaskCompletionSource SlowRequest { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly Func<string, byte[]?>? _response;

    public LocalHls(Func<string, byte[]?>? response = null)
    {
        _response = response;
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
        while ((await input.ReadLineAsync(token)) is { Length: > 0 } header) HeaderReceived?.Invoke(header);
        string path = request[1].Split('?')[0];
        if (path == "/slow.m3u8")
        {
            SlowRequest.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
        RequestedSegment |= path.EndsWith(".ts", StringComparison.Ordinal);
        byte[]? content = _response != null ? _response(path) :
            Encoding.ASCII.GetBytes((path == "/master.m3u8" ? Master : Media) + "\n");
        string mime = path.EndsWith(".m3u8", StringComparison.Ordinal) ?
            "application/vnd.apple.mpegurl" : "application/octet-stream";
        var reply = content == null ? new Reply([], "404 Not Found") : Intercept?.Invoke(path, content) ?? new Reply(content);
        string status = reply.Status;
        content = reply.Body;
        string headers = $"HTTP/1.1 {status}\r\nContent-Type: {mime}\r\n" +
            $"{reply.Headers}Content-Length: {reply.Announced ?? content.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
        if (content != null && request[0] != "HEAD") await stream.WriteAsync(content, token);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _server;
        _stop.Dispose();
    }
}
