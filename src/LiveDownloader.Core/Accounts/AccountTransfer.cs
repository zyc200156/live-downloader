using System.Security.Cryptography;

namespace LiveDownloader.Core.Accounts;

/// <summary>yt-dlp can write back to its jar. Give each invocation a disposable private copy.</summary>
internal sealed class AccountTransfer : IDisposable
{
    private const string Lease = "in-use";
    private const string Work = "parser";
    internal const string FileName = "session.txt";
    private readonly FileStream _lock;
    private readonly AccountStore _owner;
    private readonly string _root;
    internal string Folder => Path.Combine(_root, Work);

    private AccountTransfer(AccountStore owner, string path)
    {
        _owner = owner;
        _root = path;
        _lock = new(Path.Combine(path, Lease), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
    }

    public static AccountTransfer Begin(SiteAccount account)
    {
        if (account.IsWeb) throw new InvalidOperationException();
        var data = account.Read() ?? throw new InvalidOperationException();
        account.Owner.EnsureProfile();
        string root = account.Owner.TransferDirectory;
        PrivateFiles.EnsureFolder(root);
        string part = Path.Combine(root, Guid.NewGuid().ToString("N"));
        PrivateFiles.EnsureFolder(part);
        var transfer = new AccountTransfer(account.Owner, part);
        try
        {
            PrivateFiles.EnsureFolder(transfer.Folder);
            var bytes = data.Export(includeExpired: false);
            try
            {
                using var writer = new FileStream(Path.Combine(transfer.Folder, FileName), FileMode.CreateNew,
                    FileAccess.Write, FileShare.None);
                writer.Write(bytes);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
            return transfer;
        }
        catch { transfer.Dispose(); throw; }
    }

    public void Dispose()
    {
        _lock.Dispose();
        if (!Clean(_root, out bool busy) || busy) _owner.ReportCleanupFailure();
    }

    public static bool CleanStale(string root, out bool busy)
    {
        busy = false;
        try
        {
            if (!Directory.Exists(root)) return true;
            PrivateFiles.EnsureFolder(root);
            bool clean = true;
            foreach (string sub in Directory.EnumerateDirectories(root))
            {
                if (!Guid.TryParseExact(Path.GetFileName(sub), "N", out _)) continue;
                clean &= Clean(sub, out var active);
                busy |= active;
            }
            return clean;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        { return false; }
    }

    private static bool Clean(string folder, out bool busy)
    {
        busy = false;
        try
        {
            // A live owner holds the marker exclusively. Skip it even in another instance.
            PrivateFiles.CheckLocal(folder);
            string marker = Path.Combine(folder, Lease);
            string jar = Path.Combine(folder, FileName);
            // An unmarked folder is not ours to remove. It may still be under construction.
            if (!File.Exists(marker)) return !File.Exists(jar);
            PrivateFiles.CheckLocal(marker);
            FileStream gate;
            try { gate = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { busy = true; return true; }
            using (gate)
            {
                // The parser can outlive its parent and hold its current directory open.
                // Keep the marker outside that directory until writeback is no longer possible.
                string parser = Path.Combine(folder, Work);
                if (Directory.Exists(parser))
                {
                    PrivateFiles.CheckLocal(parser);
                    string copy = Path.Combine(parser, FileName);
                    if (File.Exists(copy)) PrivateFiles.CheckLocal(copy);
                    File.Delete(copy);
                    Directory.Delete(parser, recursive: false);
                }
                // Also recognize the original flat layout in earlier test builds.
                if (File.Exists(jar)) PrivateFiles.CheckLocal(jar);
                File.Delete(jar);
            }
            File.Delete(marker);
            Directory.Delete(folder, recursive: false);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (FileNotFoundException) { return true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        { return false; }
    }
}
