using System.Text.Json;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.Core.Updates;

public sealed partial class ParserInstallation
{
    public Task<StableRelease> LatestAsync(CancellationToken cancellation) =>
        WithTimeoutAsync(_source.LatestAsync, TimeSpan.FromSeconds(35), cancellation);

    public Task<string> InstallAsync(StableRelease release, IProgress<UpdateProgress>? progress,
        CancellationToken cancellation) =>
        WithTimeoutAsync(token => InstallCoreAsync(release, progress, token), TimeSpan.FromMinutes(6), cancellation);

    private static async Task<T> WithTimeoutAsync<T>(Func<CancellationToken, Task<T>> operation, TimeSpan limit,
        CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(limit);
        try { return await operation(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new UpdateFailure(UpdateError.Timeout);
        }
        catch (HttpRequestException) { throw new UpdateFailure(UpdateError.Network); }
        catch (Exception ex) when (StorageError(ex)) { throw new UpdateFailure(UpdateError.Storage); }
    }

    private async Task<string> InstallCoreAsync(StableRelease release, IProgress<UpdateProgress>? progress,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var gate = TryExclusive();
        using var previous = await SelectAsync(gate, token).ConfigureAwait(false);
        if (!release.IsNewerThan(Version)) return Version;

        progress?.Report(new(UpdateStep.Verifying, 1));
        byte[] sums = await _source.ManifestAsync(release, false, token).ConfigureAwait(false);
        byte[] signature = await _source.ManifestAsync(release, true, token).ConfigureAwait(false);
        string hash = ReleaseSignature.Verify(sums, signature);

        PrivateFiles.CheckLocal(Path.GetDirectoryName(_bundled)!);
        Directory.CreateDirectory(_directory);
        PrivateFiles.CheckLocal(_directory);
        int slot = _current.Receipt?.Slot == 0 ? 1 : 0;
        var receipt = new Receipt(release.Version, slot, sums, signature);
        var state = new Selection(receipt, _current.Receipt);
        string path = SlotPath(slot);
        string download = Path.Combine(_directory, "incoming.tmp");
        string pending = Path.Combine(_directory, "selection.tmp");
        bool moved = false;
        try
        {
            // These two reserved names are the only staging files. Reclaim leftovers after a hard exit.
            RemoveStaged(download);
            RemoveStaged(pending);
            progress?.Report(new(UpdateStep.Downloading, 5));
            await using (var output = new FileStream(download, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous))
            {
                await _source.DownloadAsync(release, output, progress, token).ConfigureAwait(false);
                if (output.Length != release.Size) throw new UpdateFailure(UpdateError.Checksum);
                output.Flush(flushToDisk: true);
            }
            progress?.Report(new(UpdateStep.CheckingFile, 82));
            using (var check = Open(download, FileShare.Read))
                await VerifyFileAsync(check, hash, token).ConfigureAwait(false);

            token.ThrowIfCancellationRequested();
            if (File.Exists(path)) PrivateFiles.CheckLocal(path);
            File.Move(download, path, overwrite: true);
            moved = true;
            using var verified = Open(path, FileShare.Read);
            await VerifyFileAsync(verified, hash, token).ConfigureAwait(false);
            progress?.Report(new(UpdateStep.Testing, 90));
            await CheckVersionAsync(path, release.Version, hash, token).ConfigureAwait(false);

            progress?.Report(new(UpdateStep.Activating, 98));
            using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, state);
                file.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            // Only the receipt changes the selected slot. Every earlier failure leaves the old selection intact.
            if (File.Exists(StatePath)) PrivateFiles.CheckLocal(StatePath);
            File.Move(pending, StatePath, overwrite: true);
            _current = new(receipt, false);
            moved = false;
            return release.Version;
        }
        finally
        {
            if (moved) TryClean(path);
            TryClean(download);
            TryClean(pending);
        }
    }

    private static void RemoveStaged(string path)
    {
        if (!File.Exists(path)) return;
        PrivateFiles.CheckLocal(path);
        File.Delete(path);
    }

    private static void TryClean(string path)
    {
        try { RemoveStaged(path); }
        catch (Exception ex) when (StorageError(ex)) { /* Retry on the next update. */ }
    }
}
