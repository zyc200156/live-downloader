using System.Text.Json;

namespace LiveDownloader.Core.Recording;

/// <summary>One small atomic record per attempt. Never persist an input, media endpoint or header.</summary>
public sealed class HistoryStore(string directory)
{
    public async Task<(RecordingResult Result, bool Saved)> RecordAsync(IRecorder recorder, RecordingRequest request,
        IProgress<RecordingProgress> progress, CancellationToken stop)
    {
        using var journal = new RecordingJournal(directory);
        var result = await recorder.RecordAsync(request with { Checkpoint = journal.Begin }, progress, stop)
            .ConfigureAwait(false);
        bool saved = TryAdd(result);
        if (saved) journal.Complete();
        return (result, saved);
    }

    public bool TryAdd(RecordingResult entry)
    {
        string path = Path.Combine(directory, $"{entry.Id:N}.json");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, entry);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: false);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public (IReadOnlyList<RecordingResult> Entries, bool Incomplete) Load()
    {
        var results = new List<RecordingResult>();
        bool incomplete = false;
        try
        {
            if (Directory.Exists(directory))
            {
                foreach (var path in Directory.EnumerateFiles(directory, "*.pending"))
                {
                    try
                    {
                        if (RecordingJournal.Inspect(path) is { } entry) results.Add(entry);
                    }
                    catch (FileNotFoundException) { /* Another instance has finished. */ }
                    catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { /* Still recording. */ }
                    catch (Exception e) when (e is JsonException or IOException or InvalidDataException or
                        ArgumentException or UnauthorizedAccessException) { incomplete = true; }
                }
                foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
                {
                    try
                    {
                        using var stream = File.OpenRead(path);
                        if (stream.Length > 65536) throw new InvalidDataException();
                        var entry = JsonSerializer.Deserialize<RecordingResult>(stream);
                        if (entry == null || !string.Equals($"{entry.Id:N}.json", Path.GetFileName(path),
                            StringComparison.OrdinalIgnoreCase) || !Enum.IsDefined(entry.Outcome) ||
                            entry.Title == null || entry.Quality == null || entry.Message == null ||
                            entry.Duration < TimeSpan.Zero || entry.Bytes < 0 ||
                            entry.FilePath != null && !IsMediaPath(entry.FilePath))
                            throw new InvalidDataException();
                        results.Add(entry);
                    }
                    catch (Exception e) when (e is JsonException or IOException or InvalidDataException or
                        ArgumentException or UnauthorizedAccessException) { incomplete = true; }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { incomplete = true; }
        return (results.AsEnumerable().Reverse().DistinctBy(entry => entry.Id).OrderByDescending(entry => entry.Started).ToList(), incomplete);
    }

    // The UI confirms an immutable snapshot. Only GUID-named metadata directly inside the
    // history directory can be removed. A recording's FilePath is never a deletion target.
    public bool TryClear(RecordingResult expected)
    {
        try
        {
            if (expected.Id == Guid.Empty) return false;
            var root = new DirectoryInfo(directory);
            if ((File.GetAttributes(root.FullName) & FileAttributes.ReparsePoint) != 0 ||
                root.Parent is { } parent && (parent.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            string key = Path.Combine(root.FullName, expected.Id.ToString("N"));
            using var pending = OpenMetadata(key + ".pending");
            using var saved = OpenMetadata(key + ".json");
            if (pending is { Length: > 65536 } || saved is { Length: > 65536 }) return false;
            if (saved != null && JsonSerializer.Deserialize<RecordingResult>(saved) != expected) return false;
            if (pending != null)
            {
                var attempt = JsonSerializer.Deserialize<RecordingResult>(pending);
                // A checkpoint can have a different path/length after a verified final rename.
                if (attempt is not { Recoverable: true, FilePath: { } source, Message: not null } ||
                    attempt.Id != expected.Id ||
                    attempt.Started != expected.Started || attempt.NameTime != expected.NameTime ||
                    attempt.Title != expected.Title ||
                    attempt.Quality != expected.Quality) return false;
                if (expected.FilePath != null && source != expected.FilePath &&
                    Recorder.FinalPath(source, attempt.NameTime ?? attempt.Started, attempt.Title, attempt.Id) != expected.FilePath)
                    return false;
                // Delete the old checkpoint first so a failed removal cannot revive it on restart.
                File.Delete(pending.Name);
            }
            if (saved != null) File.Delete(saved.Name);
            return true;
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or
            ArgumentException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static FileStream? OpenMetadata(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
                throw new InvalidDataException();
            // Active journals hold FileShare.None. Keep both handles through validation and
            // deletion, excluding writes while allowing our own delete on Windows.
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete);
        }
        catch (FileNotFoundException) { return null; }
    }

    public static bool IsMediaPath(string path) =>
        path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' &&
        !path.AsSpan(2).Contains(':') && !path.Any(char.IsControl) &&
        (path.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
}
