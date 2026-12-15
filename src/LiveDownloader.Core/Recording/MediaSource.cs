using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

/// <summary>Downloads only the selected rendition. FFmpeg receives bytes, never the remote URL or request headers.</summary>
internal sealed class MediaSource(LinkInput input, LogChannel log = default, bool? retry = null, HttpClient? client = null)
{
    public LogChannel Log { get; } = log;
    public MediaRetry Retry { get; } = new(retry, log);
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

    private async Task<HttpResponseMessage> GetAsync(MediaTrack track, MediaPart part,
        CancellationToken token, long resumeAt = 0, EntityTagHeaderValue? validator = null, bool playlist = false)
    {
        var url = part.Address;
        for (int i = 0; i < 5; i++)
        {
            if (url.Scheme is not ("http" or "https") || url.UserInfo.Length != 0)
                throw new RecordingException("媒体地址不可用，请重新解析。");

            // Apply the site boundary again after every redirect and to every HLS part.
            if (input.Account is { IsWeb: true } web && !WebRooms.MediaHost(web.Site, url))
                throw new RecordingException("网页媒体地址超出当前站点范围，请重新解析或换一个画质。");
            if (Douyin.DouyinLink.IsPlatform(input.Address) && !Douyin.DouyinLink.MediaHost(url))
                throw new RecordingException("抖音媒体地址超出支持范围，请重新解析或换一个画质。");

            bool local = input.Address.IsLoopback && url.IsLoopback &&
                input.Address.Authority.Equals(url.Authority, StringComparison.OrdinalIgnoreCase);
            using var message = new HttpRequestMessage(HttpMethod.Get, url);
            if (input.Account is { } account)
            {
                if (input.AuthorizationError != null || account.Read() is not { } auth)
                    throw new RecordingException("账号授权已变化或已过期，请检查账号管理。");
                // Recompute the scope on every redirect, playlist refresh and retry.
                if (auth.ForRequest(input.Address, url) is { } header)
                    message.Headers.TryAddWithoutValidation("Cookie", header);
            }
            if (track.BilibiliPage is { } room)
            {
                // Use the same query-free room page for public and authorized reads.
                // Only send it to the site's HTTPS media hosts, checked again on redirects.
                message.Headers.UserAgent.ParseAdd(track.UserAgent ?? PublicNetwork.UserAgent);
                if (BilibiliLive.IsMediaHost(url) && (room.AbsoluteUri == input.Address.GetLeftPart(UriPartial.Path) ||
                    input.Account?.IsWeb == true && BilibiliLive.Number(room) is { } id &&
                    BilibiliLive.Number(input.Address) == id))
                    message.Headers.Referrer = room;
            }
            else if (input.Account is { IsWeb: true, Site: AccountSite.HuyaWeb or AccountSite.DouyuWeb } channel)
            {
                if (!WebRooms.ChannelMedia(channel.Site, url) || WebRooms.Canonical(channel.Site, input.Address) is not { } page)
                    throw new RecordingException("网页直播间与媒体站点不匹配。");
                message.Headers.UserAgent.ParseAdd(WebRooms.WebViewAgent(track.UserAgent) ?? PublicNetwork.UserAgent);
                message.Headers.Referrer = new Uri(page.GetLeftPart(UriPartial.Authority));
                message.Headers.TryAddWithoutValidation("Origin", page.GetLeftPart(UriPartial.Authority));
            }
            else if (input.Account == null)
            {
                message.Headers.TryAddWithoutValidation("User-Agent", track.UserAgent ?? PublicNetwork.UserAgent);
                if (track.Referrer is { } referer && LinkInput.TryCreate(referer, out var refLink))
                    message.Headers.Referrer = new Uri(refLink.Address.GetLeftPart(UriPartial.Path));
                if (track.Origin is { } origin && LinkInput.TryCreate(origin, out var page))
                    message.Headers.TryAddWithoutValidation("Origin", page.Address.GetLeftPart(UriPartial.Authority));
            }
            else
            {
                // Do not forward arbitrary metadata supplied by a signed-in page to its CDNs.
                message.Headers.UserAgent.ParseAdd(PublicNetwork.UserAgent);
                string origin = input.Address.GetLeftPart(UriPartial.Authority);
                message.Headers.Referrer = new Uri(origin);
                message.Headers.TryAddWithoutValidation("Origin", origin);
            }
            if (part.Offset is { } start && part.Length is { } length)
                message.Headers.Range = new RangeHeaderValue(start, start + length - 1);
            if (resumeAt > 0)
            {
                message.Headers.Range = new RangeHeaderValue(resumeAt, null);
                message.Headers.IfRange = new RangeConditionHeaderValue(validator!);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(ReadTimeout);
            var response = await (client ?? (local ? Local : Public)).SendAsync(message, HttpCompletionOption.ResponseHeadersRead,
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
                bool retryLater = response.Headers.RetryAfter != null;
                response.Dispose();
                if (Douyin.DouyinLink.IsPlatform(input.Address))
                {
                    if (status == HttpStatusCode.TooManyRequests)
                        throw new RecordingException("抖音暂时限制了媒体访问频率，请稍后重试。");
                    // The server's explicit delay takes precedence over both the short
                    // disconnect retries and a fresh lookup of an expired playlist.
                    if (retryLater && status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
                        throw new RecordingException($"抖音媒体服务要求稍后再试（HTTP {(int)status}），已停止自动重试。");
                    if (playlist && status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                        throw new RecordingException("抖音播放清单已失效，请返回任务卡重新解析。")
                            { ExpiredPlaylist = true };
                }
                if (input.Account?.IsWeb == true && status == HttpStatusCode.TooManyRequests)
                    throw new RecordingException("网站限制了媒体访问频率（HTTP 429），已停止自动重试。请稍后重新解析。");
                if ((int)status is 408 or 429 or 500 or 502 or 503 or 504)
                    throw new HttpRequestException("暂时无法读取直播。", null, status);
                Log.Write(LogLevel.ERROR, $"媒体请求失败  ·  HTTP {(int)status}");
                if (track.BilibiliPage != null && status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    string mode = input.Account == null ? "公开" : input.Account.IsWeb ? "网页登录" : "授权";
                    string stage = playlist ? "HLS 清单" : track.IsHls ? "HLS 分片" : "FLV 媒体";
                    string hint = input.Account?.IsWeb == true
                        ? "已停止。请核对网页账号的播放权限和链接有效期，再重新解析。"
                        : "请核对站点权限和链接有效期后重新解析。";
                    throw new RecordingException($"{mode} · {stage}访问被拒绝（HTTP {(int)status}）。{hint}");
                }
                throw new RecordingException(status switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "媒体访问被拒绝，链接可能已经失效，请重新解析。",
                    HttpStatusCode.NotFound or HttpStatusCode.Gone => "直播分片已不可用，请重新解析。",
                    _ => "直播源暂时不可用，请检查网络后重新解析。"
                });
            }
            if (resumeAt > 0 && (response.StatusCode != HttpStatusCode.PartialContent ||
                response.Content.Headers.ContentRange?.From != resumeAt || !validator!.Equals(response.Headers.ETag)))
            {
                response.Dispose();
                throw new RecordingException("HTTP-FLV 续传位置无法确认，已保留之前的片段。");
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

    public Task<HlsPlaylist> PlaylistAsync(MediaTrack track, CancellationToken token) =>
        Retry.RunAsync(_ => ReadPlaylistAsync(track, token), token);

    private async Task<HlsPlaylist> ReadPlaylistAsync(MediaTrack track, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ReadTimeout);
        using var response = await GetAsync(track, new(track.Address), timeout.Token, playlist: true).ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(ManifestBytes, timeout.Token).ConfigureAwait(false);
        string data = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        return HlsPlaylist.Parse(response.RequestMessage!.RequestUri!, data);
    }

    public async Task CopyAsync(MediaTrack track, MediaPart part, Stream destination, CancellationToken token)
    {
        // HLS can replay a whole segment. Verify its emitted prefix before forwarding any new bytes.
        // A continuous HTTP-FLV input can only resume with a strong entity tag and an exact byte range.
        using var sent = retry == true && track.IsHls ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        long written = 0;
        EntityTagHeaderValue? tag = null;
        long? originalLength = null;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try { await Retry.RunAsync(TransferAsync, token).ConfigureAwait(false); }
        finally { ArrayPool<byte>.Shared.Return(buffer); }

        async Task<long> TransferAsync(Action restored)
        {
            long resume = track.IsHls ? 0 : written;
            if (resume > 0 && tag == null)
                throw new RecordingException("HTTP-FLV 不支持可靠续传，已保留之前的片段。");
            using var response = await GetAsync(track, part, token, resume, tag).ConfigureAwait(false);
            if (!track.IsHls)
            {
                if (resume == 0)
                {
                    originalLength = response.Content.Headers.ContentLength;
                    tag = response.Headers.ETag is { IsWeak: false } strong && response.Headers.AcceptRanges.Contains("bytes")
                        ? strong : null;
                }
                else
                {
                    var range = response.Content.Headers.ContentRange!;
                    if (range.To is not { } last || range.Length is not { } total || last != total - 1 ||
                        originalLength.HasValue && total != originalLength || response.Content.Headers.ContentLength != total - resume)
                        throw new RecordingException("HTTP-FLV 续传范围不完整，已保留之前的片段。");
                }
            }
            await using var from = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
            async ValueTask<int> ReadAsync(int max)
            {
                timer.CancelAfter(ReadTimeout);
                int count = await from.ReadAsync(buffer.AsMemory(0, max), timer.Token).ConfigureAwait(false);
                timer.CancelAfter(Timeout.InfiniteTimeSpan);
                return count;
            }

            if (track.IsHls && written > 0)
            {
                using var replay = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long remaining = written;
                while (remaining > 0)
                {
                    int count = await ReadAsync((int)Math.Min(remaining, buffer.Length)).ConfigureAwait(false);
                    if (count == 0) throw new EndOfStreamException();
                    replay.AppendData(buffer, 0, count);
                    remaining -= count;
                }
                if (!replay.GetCurrentHash().AsSpan().SequenceEqual(sent!.GetCurrentHash()))
                    throw new RecordingException("重试时直播分片内容发生变化，已保留之前的片段。");
            }

            while (true)
            {
                int read = await ReadAsync(buffer.Length).ConfigureAwait(false);
                if (read == 0) break;
                if (part.Length is { } size && read > size - written)
                    throw new RecordingException("站点返回的分片长度不符，已停止录制。");
                try { await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false); }
                catch (IOException ex) when (RecordingErrors.IsDiskFull(ex)) { throw new RecordingException("磁盘空间不足。"); }
                catch (IOException) { throw new RecordingException("封装管道已关闭，请检查磁盘空间和录制组件。"); }
                if (!track.IsHls && written == resume) restored();
                sent?.AppendData(buffer, 0, read);
                written += read;
            }
            if (written == 0 || part.Length.HasValue && part.Length != written ||
                response.Content.Headers.ContentLength is { } expected && written - resume != expected)
                throw new EndOfStreamException();
            return written;
        }
    }
}
