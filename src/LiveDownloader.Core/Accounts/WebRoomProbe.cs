using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Douyin;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Accounts;

public enum WebSignIn { Unconfirmed, Confirmed, SignedOut }

/// <summary>The site keeps its own login. The only operation is opening a supported room
/// in the dedicated browser. There is no credential, cookie or header interface.</summary>
public interface IWebRoomSession : IDisposable
{
    AccountSite Site { get; }
    bool Closed { get; }
    WebSignIn SignIn { get; }
    Task<WebRoomPage> OpenAsync(Uri address, CancellationToken token);
}

public sealed class WebRoomPage(int status, byte[]? html = null, byte[]? player = null,
    string? browserAgent = null) : IDisposable
{
    public int StatusCode { get; } = status;
    internal byte[]? Html { get; } = html;
    internal byte[]? Player { get; } = player;
    internal string? BrowserAgent { get; } = browserAgent;
    public void Dispose()
    {
        if (Html != null) CryptographicOperations.ZeroMemory(Html);
        if (Player != null) CryptographicOperations.ZeroMemory(Player);
    }
}

internal static class WebRoomProbe
{
    private static readonly StreamInfo Denied = new(ProbeState.LoginRequired,
        "网站未接受本次会话。请在账号管理中重新网页登录并确认访问权限。");
    private static readonly StreamInfo Failed = new(ProbeState.Failed,
        "未能读取直播间网页。请确认网站允许访问，或改用单站点授权文件。");

    public static async Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken token, LogChannel log)
    {
        var account = input.Account;
        if (account?.Read()?.Web is not { } browser || WebRooms.Canonical(account.Site, input.Address) is not { } room) return Denied;
        log.Write(LogLevel.INFO, "网页登录  ·  正在核对直播间状态");
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var page = await browser.OpenAsync(room, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (account.WebSignIn == WebSignIn.SignedOut) return new(ProbeState.LoginRequired, SiteAccount.SignInAgain);
                if (account.Read()?.Web != browser || page.StatusCode is 401 or 403 or >= 300 and < 400) return Denied;
                if (page.StatusCode == 429) return new(ProbeState.Failed, "网站限制了访问频率（HTTP 429），请稍后再试。");
                if (page.StatusCode == 503) return new(ProbeState.Failed, "暂时无法确认网页登录状态，请稍后重新解析或重新登录。");
                if (page.StatusCode == 422 && account.Site is AccountSite.HuyaWeb or AccountSite.DouyuWeb)
                    return new(ProbeState.NoFormats, "网页没有直接播放可核对的本场 FLV。请检查直播状态和权限，或选择其他受支持的直播间。");
                if (page.StatusCode == 502) return new(ProbeState.NoFormats, "已确认登录，网站暂未返回有效的直播画质。请稍后重新解析。");
                if (page.StatusCode != 200 || page.Html is not { Length: > 0 and <= 8 * 1024 * 1024 } bytes) return Failed;
                if (account.Site != AccountSite.Douyin && browser.SignIn != WebSignIn.Confirmed) return Denied;
                var info = account.Site switch
                {
                    AccountSite.Bilibili => BilibiliWebRoom.Read(bytes, room, page.Player, page.BrowserAgent),
                    AccountSite.Douyin => DouyinPage.Read(Encoding.UTF8.GetString(bytes), DouyinLink.Number(room)!, true, token),
                    AccountSite.KuaishouWeb => WebsitePlayer.Kuaishou(room, bytes),
                    AccountSite.TwitCastingWeb => WebsitePlayer.TwitCasting(room, bytes, page.Player),
                    AccountSite.HuyaWeb or AccountSite.DouyuWeb => WebsitePlayer.Channel(account.Site, room, bytes, page.Player, page.BrowserAgent),
                    _ => Denied
                };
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
