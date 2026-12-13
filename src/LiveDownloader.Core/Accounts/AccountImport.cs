using System.Security.Cryptography;
using System.Text;

namespace LiveDownloader.Core.Accounts;

/// <summary>Review the detected site before saving. Confirmation uses the exact data that passed validation.</summary>
public sealed class AccountImport
{
    internal SiteCookies Data { get; }
    public AccountSite Site => Data.Site;
    public AccountFileReview? Review { get; }
    public string Platform => WebsiteDomains.Label(Data.SiteKey);
    public bool Matches(SiteAccount account) => account.Site == Site && Data.SiteKey == account.SiteKey;

    private AccountImport(SiteCookies data) => Data = data;

    public static AccountImport FromBilibiliSession(string value) => new(SiteCookies.BilibiliSession(value));

    private AccountImport(byte[] bytes)
    {
        try
        {
            Data = SiteCookies.Detect(bytes, out var review);
            Review = review;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        CheckExpiry();
    }

    public static AccountImport FromFile(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".txt" or ".json"))
            throw new InvalidDataException("请选择一个本机 .txt 或 .json 授权文件。");
        byte[] bytes;
        try { bytes = PrivateFiles.Read(path, SiteCookies.MaxBytes); }
        catch (InvalidDataException) { throw new InvalidDataException("FILE-01 · 授权文件为空或超过 256 KiB。"); }
        return new(bytes);
    }

    public static AccountImport FromText(string text)
    {
        if (text.Length is 0 or > SiteCookies.MaxBytes)
            throw new InvalidDataException("FILE-01 · 未找到授权文本，或内容超过 256 KiB。");
        try { return new(new UTF8Encoding(false, true).GetBytes(text)); }
        catch (EncoderFallbackException) { throw new InvalidDataException("请粘贴有效的 UTF-8 授权文本。"); }
    }

    internal void CheckExpiry()
    {
        if (Data.LastExpiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new InvalidDataException("授权已过期，请重新选择。");
    }
}
