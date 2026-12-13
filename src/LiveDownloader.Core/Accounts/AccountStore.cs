using System.Security.Cryptography;

namespace LiveDownloader.Core.Accounts;

public interface IAccountProtection
{
    byte[] Protect(byte[] bytes, Guid id);
    byte[] Unprotect(byte[] bytes, Guid id);
}

public sealed class AccountStore(string directory, IAccountProtection protection) : IDisposable
{
    public const int IdleMinutes = 30;
    private const int ProtectedLimit = SiteCookies.MaxBytes * 2;
    private readonly List<SiteAccount> _items = [];
    private string FileName(Guid id) => Path.Combine(directory, $"{id:N}.bin");
    private volatile bool _cleanupFailed;
    private bool _readFailed;
    private volatile bool _pending;
    public bool CleanupPending => _pending || _cleanupFailed;
    public bool HasWarning => _readFailed || _cleanupFailed;
    public IReadOnlyList<SiteAccount> Items => _items;
    internal string TransferDirectory => Path.Combine(directory, "transient");

    public void Load()
    {
        ReleaseAccounts();
        _readFailed = _cleanupFailed = _pending = false;
        if (!Directory.Exists(directory)) return;
        try
        {
            PrivateFiles.EnsureFolder(directory);
            CleanTransfers();
            foreach (string file in Directory.EnumerateFiles(directory, "*.bin").Order())
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)) continue;
                try
                {
                    var encrypted = PrivateFiles.Read(file, ProtectedLimit);
                    var bytes = protection.Unprotect(encrypted, id);
                    try
                    {
                        if (bytes.Length < 2 || !Enum.IsDefined((AccountSite)bytes[0])) throw new InvalidDataException();
                        var jar = SiteCookies.Parse((AccountSite)bytes[0], bytes.AsSpan(1));
                        _items.Add(new(this, id, jar, SHA256.HashData(encrypted)));
                    }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                }
                catch (Exception ex) when (Expected(ex)) { _readFailed = true; }
            }
        }
        catch (Exception ex) when (Expected(ex)) { _readFailed = true; }
    }

    public SiteAccount Import(AccountSite site, string file, bool remember, SiteAccount? previous = null)
    {
        var import = AccountImport.FromFile(file);
        if (import.Site != site) throw new InvalidDataException("授权与所选平台不匹配。");
        return Import(import, remember, previous);
    }

    public SiteAccount Import(AccountImport import, bool remember, SiteAccount? previous = null,
        bool acceptPartial = false)
    {
        import.CheckExpiry();
        if (import.Review?.RequiresConfirmation == true && !acceptPartial)
            throw new InvalidDataException("部分记录不兼容。请先核对预览，确认是否只导入兼容记录。");
        if (remember && import.Data.Direct)
            throw new InvalidOperationException("直接授权仅限本次使用。");
        if (previous != null && !import.Matches(previous))
            throw new InvalidDataException("授权与原账号的平台不匹配。");
        return Add(import.Data, remember, previous);
    }

    public SiteAccount OpenWeb(IWebRoomSession session, SiteAccount? previous = null)
    {
        if (previous is { IsWeb: false } || _items.Any(a => a.IsWeb && a.Read()?.Web == session))
            throw new InvalidOperationException("请新建网页会话。");
        return Add(SiteCookies.Browser(session), false, previous);
    }

    public SiteAccount CreateSample(DateTimeOffset end, bool remember, SiteAccount? previous = null) =>
        Add(SiteCookies.Sample(end), remember, previous);

    private SiteAccount Add(SiteCookies jar, bool remember, SiteAccount? previous)
    {
        if (jar.Web != null && remember) throw new InvalidOperationException();
        if (previous != null && (!_items.Contains(previous) || previous.Site != jar.Site || previous.SiteKey != jar.SiteKey))
            throw new InvalidOperationException();
        Guid id = previous?.Id ?? Guid.NewGuid();
        byte[]? revision = null;
        if (remember || previous?.Remembered == true)
        {
            using var gate = TakeLock();
            if (previous != null && !IsCurrent(previous)) throw new InvalidOperationException();
            if (remember)
            {
                var content = jar.Export(includeExpired: true);
                if (content.Length > SiteCookies.MaxBytes)
                {
                    CryptographicOperations.ZeroMemory(content);
                    throw new InvalidDataException("整理后的授权文件超过 256 KiB，请精简后重试。");
                }
                var bytes = new byte[content.Length + 1];
                bytes[0] = (byte)jar.Site;
                content.CopyTo(bytes, 1);
                CryptographicOperations.ZeroMemory(content);
                byte[] encrypted;
                try { encrypted = protection.Protect(bytes, id); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
                string path = FileName(id);
                string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                bool created = false;
                try
                {
                    using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        file.Write(encrypted);
                        file.Flush(flushToDisk: true);
                    }
                    File.Move(staging, path, overwrite: previous?.Remembered == true);
                    created = false;
                }
                finally { if (created) File.Delete(staging); }
                revision = SHA256.HashData(encrypted);
            }
            else File.Delete(FileName(id));
        }

        var account = new SiteAccount(this, id, jar, revision);
        if (previous == null) _items.Add(account);
        else
        {
            previous.Revoke();
            _items[_items.IndexOf(previous)] = account;
        }
        return account;
    }

    // Called from the dispatcher. Ongoing work keeps its account until it goes idle.
    public int SignOutIdle(Func<SiteAccount, bool> occupied)
    {
        int count = 0;
        long now = Environment.TickCount64;
        foreach (var account in _items.ToArray())
        {
            if (account.Remembered || account.IsSample) continue;
            if (occupied(account)) account.LastUse = now;
            else if (account.Expired || now - account.LastUse >= IdleMinutes * 60_000L)
            {
                Remove(account);
                count++;
            }
        }
        return count;
    }

    public void Remove(SiteAccount account)
    {
        if (!_items.Contains(account)) throw new InvalidOperationException();
        if (account.Remembered)
        {
            using var gate = TakeLock();
            if (File.Exists(FileName(account.Id)))
            {
                if (!IsCurrent(account)) throw new InvalidOperationException();
                File.Delete(FileName(account.Id));
            }
        }
        account.Revoke();
        _items.Remove(account);
    }

    // Other windows must never replay an older copy after replacement or removal.
    internal bool IsCurrent(SiteAccount account)
    {
        if (account.Revision is not { } hash) return true;
        try
        {
            var bytes = PrivateFiles.Read(FileName(account.Id), ProtectedLimit);
            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), hash);
        }
        catch (Exception ex) when (Expected(ex)) { return false; }
    }

    private FileStream TakeLock()
    {
        PrivateFiles.EnsureFolder(directory);
        return new FileStream(Path.Combine(directory, "change.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    private static bool Expected(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or CryptographicException or System.Security.SecurityException;

    internal void EnsureProfile() => PrivateFiles.EnsureFolder(directory);

    public void CleanTransfers()
    {
        _cleanupFailed = false;
        bool clean = AccountTransfer.CleanStale(TransferDirectory, out bool active);
        _pending = active || !clean;
        if (!clean) ReportCleanupFailure();
    }

    internal void ReportCleanupFailure() => _cleanupFailed = true;

    private void ReleaseAccounts()
    {
        foreach (var account in _items) account.Revoke();
        _items.Clear();
    }

    public void Dispose()
    {
        ReleaseAccounts();
        if (Directory.Exists(TransferDirectory)) CleanTransfers();
    }
}
