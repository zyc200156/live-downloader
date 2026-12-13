using System.Net.Http;
using LiveDownloader.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiveDownloader.App.Controls;

public sealed class CoverImage : Border
{
    public static readonly DependencyProperty AddressesProperty = DependencyProperty.Register(
        nameof(Addresses), typeof(IReadOnlyList<Uri>), typeof(CoverImage), new PropertyMetadata(null, AddressChanged));

    private CancellationTokenSource? _request;
    internal static readonly DependencyProperty ImageClientProperty = DependencyProperty.RegisterAttached(
        "ImageClient", typeof(HttpClient), typeof(CoverImage),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public IReadOnlyList<Uri>? Addresses
    {
        get => (IReadOnlyList<Uri>?)GetValue(AddressesProperty);
        set => SetValue(AddressesProperty, value);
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
        if (!IsLoaded || Addresses is not { Count: > 0 } addresses) return;
        using var request = new CancellationTokenSource();
        _request = request;
        try
        {
            foreach (var address in addresses.Take(2))
            {
                var bitmap = await CoverLoader.LoadAsync(address, request.Token, (HttpClient?)GetValue(ImageClientProperty));
                if (_request != request || request.IsCancellationRequested) return;
                if (bitmap == null) continue;
                Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                break;
            }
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
        ConnectCallback = PublicNetwork.ConnectPublicAsync,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    });

    public static async Task<BitmapSource?> LoadAsync(Uri address, CancellationToken token, HttpClient? client = null)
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
                request.Headers.UserAgent.ParseAdd(PublicNetwork.UserAgent);
                using var response = await (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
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
}
