using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Douyin;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Accounts;

/// <summary>The site keeps its own login. The only operation is opening a numbered room
/// in the dedicated browser. There is no credential, cookie or header interface.</summary>
public interface IWebRoomSession : IDisposable
{
    AccountSite Site { get; }
    bool Closed { get; }
    Task<WebRoomPage> OpenAsync(Uri address, CancellationToken token);
}

public sealed class WebRoomPage(int status, byte[]? html = null) : IDisposable
{
    internal int Status { get; } = status;
    internal byte[]? Html { get; } = html;
    public void Dispose()
    {
        if (Html != null) CryptographicOperations.ZeroMemory(Html);
    }
}

internal static class WebRoomProbe
{
    private static readonly StreamInfo Denied = new(ProbeState.LoginRequired,
        "网站未接受本次会话。请在账号管理中重新网页登录并确认访问权限。");
    private static readonly StreamInfo Failed = new(ProbeState.Failed,
        "未能读取直播间网页。请确认网站允许访问，或改用单站点授权文件。");

    internal static Uri? Room(AccountSite site, Uri address) => site switch
    {
        AccountSite.Bilibili when BilibiliLive.Number(address) is { } id => new($"https://live.bilibili.com/{id}"),
        AccountSite.Douyin when DouyinLink.Number(address) is { } id => new($"https://live.douyin.com/{id}"),
        _ => null
    };

    public static async Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken token, LogChannel log)
    {
        var account = input.Account;
        if (account?.Read()?.Web is not { } browser || Room(account.Site, input.Address) is not { } room) return Denied;
        log.Write(LogLevel.INFO, "网页登录  ·  正在核对直播间状态");
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var page = await browser.OpenAsync(room, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (account.Read()?.Web != browser || page.Status is 401 or 403 or >= 300 and < 400) return Denied;
                if (page.Status == 429) return new(ProbeState.Failed, "网站限制了本次访问，请稍后再试。");
                if (page.Status != 200 || page.Html is not { Length: > 0 and <= 8 * 1024 * 1024 } bytes) return Failed;
                var info = account.Site == AccountSite.Bilibili
                    ? BilibiliWebRoom.Read(bytes, room)
                    : DouyinPage.Read(Encoding.UTF8.GetString(bytes), DouyinLink.Number(room)!, true, token);
                if (attempt == 0 && account.Site == AccountSite.Douyin && DouyinFormats.Missing(info))
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
                    if (!account.Available) return Denied;
                    continue;
                }
                return account.Available ? info : Denied;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or HttpRequestException or JsonException or ArgumentException or
            InvalidOperationException or FormatException or OperationCanceledException or TimeoutException)
        {
            return account.Available ? Failed : Denied;
        }
    }
}
