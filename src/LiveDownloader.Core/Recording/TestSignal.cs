using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.Core.Recording;

/// <summary>Immutable after construction. A group of local channels shares one copy of the samples.</summary>
public sealed class TestSignalLibrary
{
    internal const int Length = 90;
    private readonly Dictionary<string, byte[]> _media = [];

    public TestSignalLibrary(string sample)
    {
        using var zip = ZipFile.OpenRead(sample);
        foreach (var prefix in new[] { "", "large/" })
        {
            for (int i = -1; i < Length; i++)
            {
                string key = prefix + (i < 0 ? "init.mp4" : $"s{i:000}.m4s");
                var part = zip.GetEntry(key);
                if (part == null || part.Length is <= 0 or > 262144) throw new InvalidDataException();
                using var input = part.Open();
                var buffer = new byte[part.Length];
                input.ReadExactly(buffer);
                _media.Add(key, buffer);
            }
        }
    }

    internal byte[]? Find(string key) => _media.GetValueOrDefault(key);
}

/// <summary>A user-started HLS clock. Only loopback, GET/HEAD and a fixed set of synthetic media are served.</summary>
public sealed class TestSignal : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _prefix = $"/{Guid.NewGuid():N}/";
    private readonly Stopwatch _elapsed = new();
    private readonly Task _worker;
    private readonly TestSignalLibrary _library;
    private readonly bool _dual;
    private readonly byte[] _master;
    private const int Length = TestSignalLibrary.Length;
    private const int HeadStart = 10;
    private int _failures;
    private readonly string? _requiredCookie;
    private int _denied;
    internal int DeniedRequests => Volatile.Read(ref _denied);

    // Only affect this synthetic channel, and only its next playlist reads.
    public bool SimulateDisconnect(bool prolonged) =>
        Interlocked.CompareExchange(ref _failures, prolonged ? 4 : 2, 0) == 0;
    public void ClearDisconnect() => Interlocked.Exchange(ref _failures, 0);

    private bool DropRequest()
    {
        int pending = Volatile.Read(ref _failures);
        return pending > 0 && Interlocked.CompareExchange(ref _failures, pending - 1, pending) == pending;
    }

    public string Link { get; }

    public TestSignal(string sample) : this(new TestSignalLibrary(sample), false) { }

    internal bool Ended => _elapsed.Elapsed.TotalSeconds + HeadStart >= Length;

    public TestSignal(TestSignalLibrary library, bool dual, SiteAccount? account = null, bool douyinDemo = false)
    {
        if (douyinDemo && (!dual || account != null)) throw new InvalidOperationException();
        if (account != null)
        {
            if (!account.IsSample || account.Read() is not { } sample) throw new InvalidOperationException();
            _requiredCookie = "LD_Test=" + sample.SampleValue;
        }
        _library = library;
        _dual = dual;
        const string small = "#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=320x180,FRAME-RATE=25,CODECS=\"mp4v.20.9,mp4a.40.2\"\nclock.m3u8\n";
        const string large = "#EXT-X-STREAM-INF:BANDWIDTH=1600000,RESOLUTION=640x360,FRAME-RATE=30,CODECS=\"mp4v.20.9,mp4a.40.2\"\nlarge/clock.m3u8\n";
        _master = Encoding.ASCII.GetBytes("#EXTM3U\n#EXT-X-VERSION:7\n" + small + (dual ? large : ""));
        _listener.Start();
        Link = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{_prefix}sample.m3u8";
        _worker = ServeAsync(_stop.Token);
        if (douyinDemo) Douyin.DouyinDemo.Register(this);
    }

    private byte[] Playlist()
    {
        if (!_elapsed.IsRunning) _elapsed.Start();
        int count = Math.Min(Length, HeadStart + (int)_elapsed.Elapsed.TotalSeconds);
        var text = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:1\n" +
            "#EXT-X-PLAYLIST-TYPE:EVENT\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-MAP:URI=\"init.mp4\"\n");
        for (int i = 0; i < count; i++) text.Append($"#EXTINF:1,\ns{i:000}.m4s\n");
        if (count == Length) text.Append("#EXT-X-ENDLIST\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    private async Task ServeAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(4));
                try { await RespondAsync(client.GetStream(), timeout.Token).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally { _listener.Stop(); }
    }

    private async Task RespondAsync(NetworkStream socket, CancellationToken token)
    {
        byte[] buffer = new byte[8192];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await socket.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0) return;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        string[] lines = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n");
        string[] request = lines[0].Split(' ');
        if (request.Length != 3 || request[0] is not ("GET" or "HEAD") ||
            !request[1].StartsWith(_prefix, StringComparison.Ordinal)) return;
        if (_requiredCookie != null && !lines.Any(line =>
                line.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase) && line[7..].Trim() == _requiredCookie))
        {
            Interlocked.Increment(ref _denied);
            const string denied = "HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await socket.WriteAsync(Encoding.ASCII.GetBytes(denied), token).ConfigureAwait(false);
            return;
        }
        string file = request[1][_prefix.Length..];
        if (request[0] == "GET" && file is "clock.m3u8" or "large/clock.m3u8" && DropRequest())
        {
            const string fault = "HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await socket.WriteAsync(Encoding.ASCII.GetBytes(fault), token).ConfigureAwait(false);
            return;
        }
        byte[]? data = file switch
        {
            "sample.m3u8" => _master,
            "clock.m3u8" => Playlist(),
            "large/clock.m3u8" when _dual => Playlist(),
            _ when _dual || !file.Contains('/') => _library.Find(file),
            _ => null
        };
        if (data == null) return;

        string type = file.EndsWith(".m3u8", StringComparison.Ordinal) ? "application/vnd.apple.mpegurl" : "video/mp4";
        string header = $"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: {data.Length}\r\n" +
            "Cache-Control: no-store\r\nConnection: close\r\n\r\n";
        await socket.WriteAsync(Encoding.ASCII.GetBytes(header), token).ConfigureAwait(false);
        if (request[0] == "GET") await socket.WriteAsync(data, token).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Douyin.DouyinDemo.Remove(this);
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        await _worker.ConfigureAwait(false);
        _stop.Dispose();
    }
}
