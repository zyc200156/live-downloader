using System.Buffers;
using System.Net;
using System.Net.Http.Headers;

namespace LiveDownloader.Core.Recording;

/// <summary>Downloads only the selected rendition. FFmpeg receives bytes, never the remote URL or request headers.</summary>
internal sealed class MediaSource(LinkInput input)
{
    private const int ManifestBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(20);
    private static readonly HttpClient Public = CreateClient(false);
    private static readonly HttpClient Local = CreateClient(true);

    private static HttpClient CreateClient(bool local)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false, UseProxy = false, AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(3),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        if (!local) handler.ConnectCallback = PublicNetwork.ConnectPublicAsync;
        return new(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private async Task<HttpResponseMessage> GetAsync(MediaTrack track, MediaPart part, CancellationToken token)
    {
        var url = part.Address;
        for (int i = 0; i < 5; i++)
        {
            if (url.Scheme is not ("http" or "https") || url.UserInfo.Length != 0)
                throw new RecordingException("媒体地址不可用，请重新解析。");

            bool local = input.Address.IsLoopback && url.IsLoopback &&
                input.Address.Authority.Equals(url.Authority, StringComparison.OrdinalIgnoreCase);
            using var message = new HttpRequestMessage(HttpMethod.Get, url);
            message.Headers.TryAddWithoutValidation("User-Agent", track.UserAgent ?? "LiveDownloader/0.3");
            if (track.Referrer is { } referer && LinkInput.TryCreate(referer, out var refLink))
                message.Headers.Referrer = new Uri(refLink.Address.GetLeftPart(UriPartial.Path));
            if (track.Origin is { } origin && LinkInput.TryCreate(origin, out var page))
                message.Headers.TryAddWithoutValidation("Origin", page.Address.GetLeftPart(UriPartial.Authority));
            if (part.Offset is { } start && part.Length is { } length)
                message.Headers.Range = new RangeHeaderValue(start, start + length - 1);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(ReadTimeout);
            var response = await (local ? Local : Public).SendAsync(message, HttpCompletionOption.ResponseHeadersRead,
                timeout.Token).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } next)
            {
                response.Dispose();
                if (!Uri.TryCreate(url, next, out var target) || url.Scheme == "https" && target.Scheme != "https")
                    throw new RecordingException("直播源重定向失败，请重新解析。");
                url = target;
                continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                response.Dispose();
                throw new RecordingException(status switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "媒体访问被拒绝，链接可能已经失效，请重新解析。",
                    HttpStatusCode.NotFound or HttpStatusCode.Gone => "直播分片已不可用，请重新解析。",
                    _ => "直播源暂时不可用，请检查网络后重新解析。"
                });
            }
            if (part.Offset != null && (response.StatusCode != HttpStatusCode.PartialContent ||
                response.Content.Headers.ContentRange?.From != part.Offset ||
                response.Content.Headers.ContentRange?.To != part.Offset + part.Length - 1))
            {
                response.Dispose();
                throw new RecordingException("站点未返回请求的媒体范围，已停止录制。");
            }
            return response;
        }
        throw new RecordingException("直播源重定向次数过多。");
    }

    public async Task<HlsPlaylist> PlaylistAsync(MediaTrack track, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ReadTimeout);
        using var response = await GetAsync(track, new(track.Address), timeout.Token).ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(ManifestBytes, timeout.Token).ConfigureAwait(false);
        string data = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        return HlsPlaylist.Parse(response.RequestMessage!.RequestUri!, data);
    }

    public async Task CopyAsync(MediaTrack track, MediaPart part, Stream destination, CancellationToken token)
    {
        using var response = await GetAsync(track, part, token).ConfigureAwait(false);
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        long total = 0;
        try
        {
            while (true)
            {
                timer.CancelAfter(ReadTimeout);
                int read = await source.ReadAsync(buffer, timer.Token).ConfigureAwait(false);
                timer.CancelAfter(Timeout.InfiniteTimeSpan);
                if (read == 0) break;
                await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                total += read;
            }
            if (total == 0 || part.Length.HasValue && part.Length != total)
                throw new RecordingException("未取得完整媒体分片，已保留收到的内容。");
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}
