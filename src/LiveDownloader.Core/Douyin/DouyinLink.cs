namespace LiveDownloader.Core.Douyin;

/// <summary>Only an explicit desktop room number identifies a recording target.</summary>
internal static class DouyinLink
{
    public const string Origin = "https://live.douyin.com";
    public static bool IsPlatform(Uri uri) => uri.IdnHost == "douyin.com" ||
        uri.IdnHost.EndsWith(".douyin.com", StringComparison.OrdinalIgnoreCase);

    public static string? Number(Uri uri)
    {
        if (!Secure(uri) || uri.IdnHost != "live.douyin.com") return null;
        string path = uri.AbsolutePath;
        string id = path[1..];
        if (id.EndsWith('/')) id = id[..^1];
        return id.Length is > 0 and <= 20 && id.All(char.IsAsciiDigit) ? id : null;
    }

    public static bool ShortLink(Uri uri) => Secure(uri) && uri.IdnHost == "v.douyin.com" &&
        uri.AbsolutePath.Trim('/') is { Length: > 0 and <= 80 } key &&
        key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static Uri Canonical(Uri uri) => Number(uri) is { } id ? new Uri($"{Origin}/{id}") :
        ShortLink(uri) ? new Uri(uri.GetLeftPart(UriPartial.Path)) : uri;

    public static bool Secure(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == "https" &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0;

    public static bool MediaHost(Uri uri) => Secure(uri) && uri.Fragment.Length == 0 &&
        uri.HostNameType == UriHostNameType.Dns &&
        uri.IdnHost.EndsWith(".douyincdn.com", StringComparison.OrdinalIgnoreCase);

    // A share message can contain prose around one URL. Never choose between two links.
    public static string FromShareText(string value)
    {
        if (!value.Any(char.IsWhiteSpace)) return value;
        string? found = null;
        foreach (string word in value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!word.Contains("://", StringComparison.Ordinal)) continue;
            if (found != null || !Uri.TryCreate(word, UriKind.Absolute, out var uri) ||
                Number(uri) == null && !ShortLink(uri)) return value;
            found = word;
        }
        return found ?? value;
    }
}
