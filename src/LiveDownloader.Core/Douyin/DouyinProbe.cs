using System.Net;
using System.Text;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Douyin;

/// <summary>Read one public desktop room page. Never execute page scripts or reuse a browser profile.</summary>
internal sealed class DouyinProbe(HttpClient http)
{
    private const int PageLimit = 8 * 1024 * 1024;
    internal static DouyinProbe Default { get; } = new(new HttpClient(new SocketsHttpHandler
    {
        UseCookies = false,
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = PublicNetwork.ConnectPublicAsync,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(3)
    }) { Timeout = Timeout.InfiniteTimeSpan });

    internal static readonly StreamInfo InvalidRoom = new(ProbeState.Invalid,
        "请在电脑浏览器中打开抖音直播间，复制地址栏的 https://live.douyin.com/数字房间号。");
    internal static readonly StreamInfo Restricted = new(ProbeState.Failed,
        "抖音限制了本次访问或要求额外验证。请在官方页面确认访问权限，暂不能录制。");
    internal static readonly StreamInfo Short = new(ProbeState.Invalid,
        "未能确认分享链接对应的抖音直播间，请改用电脑浏览器地址栏的完整直播间链接。");
    internal static StreamInfo Login(bool authorized) => new(ProbeState.LoginRequired, authorized
        ? "抖音未接受此授权，请确认账号状态和直播间权限。"
        : "抖音要求登录，请选择本人有权使用的抖音授权和完整直播间地址。");

    private static StreamInfo Invalid(Uri uri) =>
        uri.IdnHost is "douyin.com" or "www.douyin.com" && uri.AbsolutePath.StartsWith("/video/", StringComparison.Ordinal)
            ? new(ProbeState.NotLive, "这是抖音短视频，请复制正在直播的直播间链接。")
            : uri.IdnHost == "v.douyin.com" ? Short : InvalidRoom;

    internal async Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken token, LogChannel log)
    {
        bool authorized = input.Account != null;
        Uri page = input.Address;
        bool share = DouyinLink.ShortLink(page);
        if (!share && DouyinLink.Number(page) == null) return Invalid(page);
        if (authorized && (share || input.AuthorizationError != null)) return Login(true);
        log.Write(LogLevel.INFO, "抖音  ·  正在核对直播间状态");
        try
        {
            // Follow only a public share redirect into another short link or a numbered room.
            // Once a room is chosen it must not switch targets, including during preflight.
            for (int i = 0; i < 4; i++)
            {
                token.ThrowIfCancellationRequested();
                using var request = new HttpRequestMessage(HttpMethod.Get, page);
                request.Headers.UserAgent.ParseAdd(PublicNetwork.UserAgent);
                request.Headers.Accept.ParseAdd("text/html, application/json");
                if (input.Account is { } account)
                {
                    var header = account.Read()?.ForRequest(input.Address, page);
                    if (header == null) return Login(true);
                    request.Headers.TryAddWithoutValidation("Cookie", header);
                }
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false);
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                {
                    if (!share || authorized || response.Headers.Location is not { } next ||
                        !Uri.TryCreate(page, next, out var target) || !DouyinLink.Secure(target))
                        return share ? Short : Restricted;
                    if (!DouyinLink.ShortLink(target) && DouyinLink.Number(target) == null)
                        return Invalid(target).State == ProbeState.NotLive ? Invalid(target) : Short;
                    page = DouyinLink.Canonical(target);
                    share = DouyinLink.ShortLink(page);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    return response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => Login(authorized),
                        HttpStatusCode.Forbidden or HttpStatusCode.UnavailableForLegalReasons => Restricted,
                        HttpStatusCode.NotFound or HttpStatusCode.Gone => share ? Short : InvalidRoom,
                        HttpStatusCode.TooManyRequests => new(ProbeState.Failed, "抖音暂时限制了访问频率，请稍后重试。"),
                        _ => new(ProbeState.Failed, "抖音直播间暂不可用，请稍后重试。")
                    };
                if (share || DouyinLink.Number(page) is not { } id) return Short;
                if (response.Content.Headers.ContentLength > PageLimit)
                    return new(ProbeState.Failed, "抖音直播间页面过大，无法安全解析。");
                if (response.Content.Headers.ContentType?.MediaType is { } type &&
                    type is not ("text/html" or "application/json" or "text/plain" or "application/xhtml+xml"))
                    return InvalidRoom;

                await response.Content.LoadIntoBufferAsync(PageLimit, token).ConfigureAwait(false);
                byte[] bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (authorized && input.Account!.Read() == null) return Login(true);
                var result = DouyinPage.Read(Encoding.UTF8.GetString(bytes), id, authorized, token);
                token.ThrowIfCancellationRequested();
                // Only fixed, non-identifying diagnostics from DouyinFormats.
                if (result.State == ProbeState.NoFormats) log.Write(LogLevel.WARN, result.Message);
                return result;
            }
            return Short;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UriFormatException)
        {
            token.ThrowIfCancellationRequested();
            return new(ProbeState.Failed, "无法读取抖音直播间，请检查网络和站点可用性。");
        }
    }
}
