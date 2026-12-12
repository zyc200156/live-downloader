using System.Diagnostics.CodeAnalysis;

namespace LiveDownloader.Core;

/// <summary>Only the host is suitable for the card. Never log the address or its comparison key.</summary>
public sealed class LinkInput
{
    public const int MaxBatch = 20;
    public const int MaxLength = 8192;
    public Uri Address { get; }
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
