using System.Diagnostics.CodeAnalysis;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Douyin;

namespace LiveDownloader.Core;

/// <summary>Only the host is suitable for the card. Never log the address or its comparison key.</summary>
public sealed class LinkInput
{
    public const int MaxBatch = 20;
    public const int MaxLength = 8192;
    public SiteAccount? Account { get; private init; }
    public Uri Address { get; }
    public LinkInput WithAccount(SiteAccount account) => new(Address) { Account = account };

    public string? AuthorizationError => Account switch
    {
        null => null,
        { Revoked: true } => "账号已移除或已更换，请修改链接并重新选择账号。",
        { WebSignIn: WebSignIn.SignedOut } => SiteAccount.SignInAgain,
        { Expired: true } => "授权已过期，请在账号管理中重新导入。",
        { Site: AccountSite.Bilibili, IsWeb: true } when !Account.Accepts(Address) =>
            "使用哔哩哔哩网页登录时，请复制 live.bilibili.com 的完整 HTTPS 数字直播间链接。",
        { Site: AccountSite.HuyaWeb } when !Account.Accepts(Address) =>
            "请使用 https://www.huya.com/数字房间号 形式的虎牙直播间链接。",
        { Site: AccountSite.DouyuWeb } when !Account.Accepts(Address) =>
            "请使用 https://www.douyu.com/数字房间号 形式的斗鱼直播间链接。",
        { Site: AccountSite.KuaishouWeb } when !Account.Accepts(Address) =>
            "请使用 https://live.kuaishou.com/u/主播标识 形式的快手直播间链接。",
        { Site: AccountSite.TwitCastingWeb } when !Account.Accepts(Address) =>
            "请使用 https://twitcasting.tv/主播标识 形式的直播主页，不能使用回放链接。",
        { Site: AccountSite.Douyin } when DouyinLink.IsPlatform(Address) && !Account.Accepts(Address) =>
            "使用抖音账号时，请从电脑浏览器复制完整的 HTTPS 数字直播间链接。分享短链不能携带授权。",
        _ when !Account.Accepts(Address) => "链接与账号平台不匹配，请使用对应平台的 HTTPS 直播间链接。",
        _ => null
    };
    public string Host => Address.IdnHost;
    public bool IsDouyinRoom => DouyinLink.Number(Address) != null || DouyinLink.ShortLink(Address);
    public string Key { get; }

    private LinkInput(Uri address)
    {
        Address = address;
        // Preserve path case, query order and signatures. Fragments are local to the browser.
        Key = address.GetLeftPart(UriPartial.Query);
    }

    public override string ToString() => Host;

    public static string[] Lines(string input) =>
        input.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool TryCreate(string line, [NotNullWhen(true)] out LinkInput? result)
    {
        result = null;
        var value = line.Trim();
        if (value.Length is 0 or > MaxLength) return false;
        if (value.Contains("douyin.com/", StringComparison.OrdinalIgnoreCase))
        {
            try { value = DouyinLink.FromShareText(value); }
            catch (UriFormatException) { return false; }
        }
        if (value.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch) || ch == '\\') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || address.Host.Length == 0 ||
            address.UserInfo.Length != 0 || address.Port is <= 0 or > 65535)
            return false;
        try
        {
            _ = address.IdnHost;
            // Identify duplicate rooms without storing share tracking parameters.
            result = new LinkInput(DouyinLink.Canonical(address));
            return true;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }
}
