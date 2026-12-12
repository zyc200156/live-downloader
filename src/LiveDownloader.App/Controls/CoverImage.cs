using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiveDownloader.App.Controls;

public sealed class CoverImage : Border
{
    public static readonly DependencyProperty AddressProperty = DependencyProperty.Register(
        nameof(Address), typeof(Uri), typeof(CoverImage), new PropertyMetadata(null, AddressChanged));

    private CancellationTokenSource? _request;
    public Uri? Address
    {
        get => (Uri?)GetValue(AddressProperty);
        set => SetValue(AddressProperty, value);
    }

    public CoverImage()
    {
        Loaded += (_, _) => { if (Background == null) Refresh(); };
        Unloaded += (_, _) => _request?.Cancel();
    }

    private static void AddressChanged(DependencyObject d, DependencyPropertyChangedEventArgs _)
    {
        var image = (CoverImage)d;
        image.Background = null;
        image.Refresh();
    }

    private async void Refresh()
    {
        _request?.Cancel();
        if (!IsLoaded || Address is not { } address) return;
        using var request = new CancellationTokenSource();
        _request = request;
        try
        {
            var bitmap = await CoverLoader.LoadAsync(address, request.Token);
            if (_request == request && !request.IsCancellationRequested && bitmap is not null)
                Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        }
        finally { if (_request == request) _request = null; }
    }
}

internal static class CoverLoader
{
    private const int ByteLimit = 3 * 1024 * 1024;
    private static readonly SemaphoreSlim Slots = new(4, 4);
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = ConnectPublicAsync,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    });

    public static async Task<BitmapSource?> LoadAsync(Uri address, CancellationToken token)
    {
        if (address.Scheme is not ("https" or "http") || !address.IsDefaultPort || address.IsLoopback ||
            address.UserInfo.Length != 0) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await Slots.WaitAsync(timeout.Token).ConfigureAwait(false);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                request.Headers.UserAgent.ParseAdd("LiveDownloader/0.2");
                using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > ByteLimit ||
                    response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                    return null;
                await response.Content.LoadIntoBufferAsync(ByteLimit, timeout.Token).ConfigureAwait(false);
                var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
                return await Task.Run(() => Decode(bytes), timeout.Token).ConfigureAwait(false);
            }
            finally { Slots.Release(); }
        }
        catch (Exception)
        {
            // A slow, unavailable or unsupported cover must never fail a live task.
            return null;
        }
    }

    private static BitmapSource? Decode(byte[] bytes)
    {
        using var source = new MemoryStream(bytes, writable: false);
        var frames = BitmapDecoder.Create(source, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames;
        if (frames.Count == 0) return null;
        var frame = frames[0];
        if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 ||
            (long)frame.PixelWidth * frame.PixelHeight > 32_000_000) return null;
        source.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (frame.PixelWidth > frame.PixelHeight) image.DecodePixelWidth = Math.Min(480, frame.PixelWidth);
        else image.DecodePixelHeight = Math.Min(480, frame.PixelHeight);
        image.StreamSource = source;
        image.EndInit();
        image.Freeze();
        return image;
    }

    // Metadata is untrusted. Connect to a checked address directly and never follow redirects.
    private static async ValueTask<Stream> ConnectPublicAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var host = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(host.Host, token).ConfigureAwait(false);
        var allowed = addresses.Where(IsPublic).ToArray();
        if (allowed.Length == 0) throw new HttpRequestException();
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, host.Port, token).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (bytes.Length == 16)
            return (bytes[0] & 0xe0) == 0x20 && !IPAddress.IsLoopback(address) &&
                !(bytes[0] == 0x20 && bytes[1] == 0x02);
        return bytes[0] is not (0 or 10 or 127 or >= 224) &&
            !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127) &&
            !(bytes[0] == 169 && bytes[1] == 254) && !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31) &&
            !(bytes[0] == 192 && bytes[1] is 0 or 168) && !(bytes[0] == 198 && bytes[1] is 18 or 19);
    }
}
