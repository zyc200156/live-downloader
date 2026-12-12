using System.Text.Json;

namespace LiveDownloader.Core.Recording;

/// <summary>One small atomic record per attempt. Never persist an input, media endpoint or header.</summary>
public sealed class HistoryStore(string directory)
{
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
        return (results.OrderByDescending(entry => entry.Started).ToList(), incomplete);
    }

    public static bool IsMediaPath(string path) =>
        path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' &&
        !path.AsSpan(2).Contains(':') && !path.Any(char.IsControl) &&
        (path.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
}
