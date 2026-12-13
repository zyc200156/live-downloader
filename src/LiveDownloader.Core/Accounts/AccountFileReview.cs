namespace LiveDownloader.Core.Accounts;

/// <summary>A safe preview. No file name, host, field names or values are retained here.</summary>
public sealed class AccountFileReview
{
    internal AccountFileReview(bool json) => IsJson = json;
    internal bool IsJson { get; }
    public string Format => IsJson ? "JSON" : "Netscape TXT";
    public int Accepted { get; internal set; }
    public int Inactive { get; internal set; }
    public int Repeated { get; internal set; }
    public int Incompatible { get; internal set; }
    public int? FirstIncompatibleLine { get; internal set; }
    public bool RequiresConfirmation => Incompatible > 0;
}
