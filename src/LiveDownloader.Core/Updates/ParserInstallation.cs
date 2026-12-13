using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.Core.Updates;

/// <summary>The bundled binary stays immutable. A small atomic receipt selects one of two local files.</summary>
public sealed partial class ParserInstallation
{
    private sealed record Receipt(string Version, int Slot, byte[] Sums, byte[] Signature);
    private sealed record Selection(Receipt Active, Receipt? Previous);
    private sealed record Running(Receipt? Receipt, bool FellBack);
    private readonly string _bundled;
    private readonly string _directory;
    private readonly IReleaseSource _source;
    private readonly SemaphoreSlim _testing = new(1, 1);
    private readonly Dictionary<string, string> _checked = [];
    private volatile Running _current = new(null, false);
    private string StatePath => Path.Combine(_directory, "active.json");
    private string SlotPath(int slot) => Path.Combine(_directory, slot == 0 ? "parser-a.exe" : "parser-b.exe");

    public string Version => _current.Receipt?.Version ?? YtDlpProbe.Version;
    public bool FellBack => _current.FellBack;

    public ParserInstallation(string executable) : this(executable, new GitHubReleases()) { }

    internal ParserInstallation(string executable, IReleaseSource source)
    {
        _bundled = Path.GetFullPath(executable);
        _directory = Path.Combine(Path.GetDirectoryName(_bundled)!, "updates");
        _source = source;
    }

    // Readers include the entire recording, not just the short-lived process that resolves the URL.
    // Windows file sharing gives separate windows and separate application processes the same barrier.
    internal FileStream EnterUse() => Open(_bundled, FileShare.Read);
    private static FileStream Open(string path, FileShare share) =>
        new(path, FileMode.Open, FileAccess.Read, share, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private FileStream TryExclusive()
    {
        try { return Open(_bundled, FileShare.None); }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { throw new UpdateFailure(UpdateError.Busy); }
        catch (Exception ex) when (StorageError(ex)) { throw new UpdateFailure(UpdateError.Storage); }
    }

    public bool IsInUse()
    {
        try { using var idle = TryExclusive(); return false; }
        catch (UpdateFailure failure) { return failure.Error == UpdateError.Busy; }
    }

    public async Task RefreshAsync(CancellationToken cancellation)
    {
        try
        {
            using var lease = EnterUse();
            using var selected = await SelectAsync(lease, cancellation).ConfigureAwait(false);
        }
        catch (Exception ex) when (StorageError(ex))
        {
            if (ex is IOException && (ex.HResult & 0xffff) is 32 or 33) throw new UpdateFailure(UpdateError.Busy);
            throw new UpdateFailure(UpdateError.Storage);
        }
    }

    private static bool StorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        System.Security.SecurityException or NotSupportedException;

    private Selection? ReadSelection()
    {
        if (!File.Exists(StatePath)) return null;
        var data = PrivateFiles.Read(StatePath, 512 * 1024);
        var selection = JsonSerializer.Deserialize<Selection>(data,
            new JsonSerializerOptions { MaxDepth = 5, AllowDuplicateProperties = false });
        if (selection?.Active == null) throw new InvalidDataException();
        return selection;
    }

    // A null result means the caller's already open, verified bundle handle is the executable.
    internal async Task<FileStream?> SelectAsync(FileStream bundled, CancellationToken token)
    {
        bool fallback = false;
        Selection? selection = null;
        try { selection = ReadSelection(); }
        catch (Exception e) when (StorageError(e) || e is InvalidDataException or JsonException) { fallback = true; }
        if (selection != null)
        {
            foreach (var entry in new[] { selection.Active, selection.Previous })
            {
                if (entry == null) continue;
                if (StableRelease.Valid(entry.Version) && string.CompareOrdinal(entry.Version, YtDlpProbe.Version) <= 0)
                    continue;
                FileStream? file = null;
                try
                {
                    if (!StableRelease.Valid(entry.Version) || entry.Slot is not (0 or 1) ||
                        entry.Sums == null || entry.Signature == null) throw new InvalidDataException();
                    string hash = ReleaseSignature.Verify(entry.Sums, entry.Signature);
                    string path = SlotPath(entry.Slot);
                    PrivateFiles.CheckLocal(path);
                    file = Open(path, FileShare.Read);
                    await VerifyFileAsync(file, hash, token).ConfigureAwait(false);
                    await CheckVersionAsync(file.Name, entry.Version, hash, token).ConfigureAwait(false);
                    _current = new(entry, fallback);
                    var selected = file;
                    file = null;
                    return selected;
                }
                catch (Exception e) when (StorageError(e) || e is InvalidDataException or UpdateFailure) { fallback = true; }
                finally { file?.Dispose(); }
            }
        }
        await VerifyFileAsync(bundled, YtDlpProbe.BundledHash, token).ConfigureAwait(false);
        _current = new(null, fallback);
        return null;
    }

    private static async Task VerifyFileAsync(FileStream file, string hash, CancellationToken token)
    {
        if (file.Length is <= 0 or > 96 * 1024 * 1024) throw new UpdateFailure(UpdateError.Checksum);
        file.Position = 0;
        var digest = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
        if (!Convert.ToHexString(digest).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new UpdateFailure(UpdateError.Checksum);
    }

    // The signed sums authenticate bytes, not the tag. Check the authenticated program's own version too.
    private async Task CheckVersionAsync(string file, string expected, string hash, CancellationToken token)
    {
        await _testing.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!_checked.TryGetValue(hash, out var actual))
            {
                actual = await SelfTestAsync(file, token).ConfigureAwait(false);
                _checked[hash] = actual;
            }
            if (actual != expected) throw new UpdateFailure(UpdateError.Version);
        }
        finally { _testing.Release(); }
    }

    private static async Task<string> SelfTestAsync(string path, CancellationToken token)
    {
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path)!,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            ArgumentList = { "--ignore-config", "--no-plugin-dirs", "--no-js-runtimes", "--no-remote-components", "--version" }
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var process = new Process { StartInfo = start };
        try
        {
            token.ThrowIfCancellationRequested();
            if (!process.Start()) throw new UpdateFailure(UpdateError.Version);
            try
            {
                process.StandardInput.Close();
                using var registration = timeout.Token.Register(() => YtDlpProbe.Terminate(process));
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                await Task.WhenAll(output, error, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
                timeout.Token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0) throw new UpdateFailure(UpdateError.Version);
                return (await output.ConfigureAwait(false)).Trim();
            }
            finally { YtDlpProbe.Terminate(process); }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            throw new UpdateFailure(UpdateError.Version);
        }
    }
}
