using System.Diagnostics.CodeAnalysis;
using LiveDownloader.Core.Accounts;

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
        { Expired: true } => "授权已过期，请在账号管理中重新导入。",
        _ when !Account.Accepts(Address) => "链接与账号平台不匹配，请使用对应平台的 HTTPS 直播间链接。",
        _ => null
    };
    public string Host => Address.IdnHost;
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
        if (value.Length is 0 or > MaxLength ||
            value.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch) || ch == '\\') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || address.Host.Length == 0 ||
            address.UserInfo.Length != 0 || address.Port is <= 0 or > 65535)
            return false;
        try
        {
            _ = address.IdnHost;
            result = new LinkInput(address);
            return true;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }
}
