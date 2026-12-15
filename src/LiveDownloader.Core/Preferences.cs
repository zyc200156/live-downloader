using System.Text.Json;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core;

public sealed record Preferences(string DirectoryPath, int DefaultHeight,
    RecordingContainer DefaultContainer = RecordingContainer.Mkv, int RecordingLimit = 4,
    bool RetryOnDisconnect = true, bool UseAuthorizedRoomTitle = false, TimeSpan? DefaultDuration = null)
{
    public const int MaxRecordings = 6;
    internal bool ValidLimit => RecordingLimit is >= 1 and <= MaxRecordings;
    internal bool ValidDuration => DefaultDuration is not { } limit ||
        limit >= TimeSpan.FromSeconds(1) && limit <= RecordingRequest.MaxDuration &&
        limit.Ticks % TimeSpan.TicksPerSecond == 0;
    public static readonly IReadOnlyList<int> Heights = [0, 2160, 1440, 1080, 720, 480, 360];

    public static Preferences Defaults()
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (!IsLocalDirectory(folder))
            folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new(folder, 0);
    }

    public static bool IsLocalDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':')
            return false;
        try
        {
            return new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable &&
                Directory.Exists(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public sealed class PreferenceStore(string file)
{
    public string AccountDirectory => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "accounts");
    public string HistoryDirectory => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "history");

    public static PreferenceStore ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LiveDownloader", "preferences.json"));

    public Preferences Load(out string? warning)
    {
        warning = null;
        var defaults = Preferences.Defaults();
        if (!File.Exists(file)) return defaults;
        try
        {
            using var stream = File.OpenRead(file);
            if (stream.Length > 65536) throw new InvalidDataException();
            var saved = JsonSerializer.Deserialize<Preferences>(stream);
            if (saved is null || !saved.ValidLimit || !saved.ValidDuration || !Preferences.Heights.Contains(saved.DefaultHeight) ||
                !Enum.IsDefined(saved.DefaultContainer))
                throw new InvalidDataException();
            if (Preferences.IsLocalDirectory(saved.DirectoryPath))
                return saved;

            warning = "原保存目录不可用，已临时使用系统目录。请在偏好设置中重新选择。";
            return saved with { DirectoryPath = defaults.DirectoryPath };
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            warning = "无法读取已保存的设置，暂用初始值。手动保存后将替换原设置。";
            return defaults;
        }
    }

    public bool TrySave(Preferences value, out string? warning)
    {
        if (!Preferences.IsLocalDirectory(value.DirectoryPath))
        {
            warning = "请选择一个可以访问的本地文件夹。";
            return false;
        }
        if (!value.ValidLimit)
        {
            warning = $"并发上限应为 1 至 {Preferences.MaxRecordings} 路。";
            return false;
        }
        if (!value.ValidDuration)
        {
            warning = "默认录制时长应为 1 秒至 99 小时 59 分 59 秒的整秒数。";
            return false;
        }
        if (!Enum.IsDefined(value.DefaultContainer))
        {
            warning = "请选择有效的封装格式。";
            return false;
        }
        if (!Preferences.Heights.Contains(value.DefaultHeight))
        {
            warning = "请选择列表中的分辨率。";
            return false;
        }

        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, file, overwrite: true);
            warning = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warning = "无法保存设置，请检查磁盘空间或文件夹权限。原设置未更改。";
            return false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
