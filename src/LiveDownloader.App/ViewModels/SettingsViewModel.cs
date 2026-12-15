using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

public sealed record QualityChoice(int Height)
{
    public override string ToString() => Height == 0 ? "最高可用" : $"{Height}p";
}

public sealed class SettingsViewModel : NotifyBase
{
    private readonly PreferenceStore _store;
    private Preferences _saved;
    private string? _temporary;
    private string _directory;
    private QualityChoice _choice;
    private RecordingContainer _container;
    private int _limit;
    private bool _retry;
    private bool _roomTitle;

    public SettingsViewModel(PreferenceStore store)
    {
        _store = store;
        _saved = store.Load(out var warning);
        StartupWarning = warning;
        _directory = _saved.DirectoryPath;
        _choice = new(_saved.DefaultHeight);
        _container = _saved.DefaultContainer;
        _limit = _saved.RecordingLimit;
        _retry = _saved.RetryOnDisconnect;
        _roomTitle = _saved.UseAuthorizedRoomTitle;
        Duration.Reset(_saved.DefaultDuration);
        Duration.PropertyChanged += (_, _) => Notify(nameof(HasChanges));
    }

    public IReadOnlyList<QualityChoice> Choices { get; } = Preferences.Heights.Select(h => new QualityChoice(h)).ToList();
    public string? StartupWarning { get; }
    public string DefaultDirectory => _saved.DirectoryPath;
    public int DefaultHeight => _saved.DefaultHeight;
    public RecordingContainer DefaultContainer => _saved.DefaultContainer;
    public DurationDraft Duration { get; } = new();
    public TimeSpan? DefaultDuration => _saved.DefaultDuration;
    public int RecordingLimit => _saved.RecordingLimit;
    public bool UseAuthorizedRoomTitle => _saved.UseAuthorizedRoomTitle;
    public bool RetryOnDisconnect => _saved.RetryOnDisconnect;
    public IReadOnlyList<int> Limits { get; } = Enumerable.Range(1, Preferences.MaxRecordings).ToArray();
    public string EffectiveDirectory => _temporary ?? DefaultDirectory;
    public bool HasTemporary => _temporary != null;
    public string FolderKind => HasTemporary ? "临时目录" : "默认目录";
    public bool HasChanges => _directory != _saved.DirectoryPath || _choice.Height != _saved.DefaultHeight ||
        _container != _saved.DefaultContainer || _limit != _saved.RecordingLimit || _retry != _saved.RetryOnDisconnect ||
        _roomTitle != _saved.UseAuthorizedRoomTitle || !Duration.TryRead(out var limit) || limit != DefaultDuration;

    public bool RoomTitleDraft
    {
        get => _roomTitle;
        set { if (Set(ref _roomTitle, value)) Notify(nameof(HasChanges)); }
    }

    public bool RetryDraft
    {
        get => _retry;
        set { if (Set(ref _retry, value)) Notify(nameof(HasChanges)); }
    }

    public int LimitDraft
    {
        get => _limit;
        set { if (Set(ref _limit, value)) Notify(nameof(HasChanges)); }
    }

    public RecordingContainer ContainerDraft
    {
        get => _container;
        set { if (Set(ref _container, value)) Notify(nameof(HasChanges)); }
    }

    public string DirectoryDraft
    {
        get => _directory;
        set { if (Set(ref _directory, value)) Notify(nameof(HasChanges)); }
    }

    public QualityChoice QualityDraft
    {
        get => _choice;
        set { if (value is not null && Set(ref _choice, value)) Notify(nameof(HasChanges)); }
    }

    public void Discard()
    {
        DirectoryDraft = _saved.DirectoryPath;
        QualityDraft = new(_saved.DefaultHeight);
        ContainerDraft = _saved.DefaultContainer;
        LimitDraft = _saved.RecordingLimit;
        RetryDraft = _saved.RetryOnDisconnect;
        RoomTitleDraft = _saved.UseAuthorizedRoomTitle;
        Duration.Reset(DefaultDuration);
    }

    public string? Save()
    {
        if (!Duration.TryRead(out var duration)) return DurationDraft.Error;
        var updated = new Preferences(DirectoryDraft, QualityDraft.Height, ContainerDraft, LimitDraft, RetryDraft,
            RoomTitleDraft, duration);
        if (!_store.TrySave(updated, out var error)) return error;
        _saved = updated;
        Notify(nameof(HasChanges));
        Notify(nameof(DefaultDirectory));
        Notify(nameof(DefaultHeight));
        Notify(nameof(DefaultContainer));
        Notify(nameof(DefaultDuration));
        Notify(nameof(RecordingLimit));
        Notify(nameof(RetryOnDisconnect));
        Notify(nameof(UseAuthorizedRoomTitle));
        NotifyFolder();
        return null;
    }

    public string? UseTemporary(string directory)
    {
        if (!Preferences.IsLocalDirectory(directory)) return "该目录已不可用，请选择本地文件夹。";
        if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
                          Path.TrimEndingDirectorySeparator(Path.GetFullPath(DefaultDirectory)),
                          StringComparison.OrdinalIgnoreCase))
            return "所选目录就是默认目录。请选择其他位置或恢复默认。";
        _temporary = directory;
        NotifyFolder();
        return null;
    }

    public void RestoreDefault()
    {
        _temporary = null;
        NotifyFolder();
    }

    public void NotifyFolder()
    {
        Notify(nameof(EffectiveDirectory));
        Notify(nameof(HasTemporary));
        Notify(nameof(FolderKind));
        Notify(nameof(DiskLabel));
        Notify(nameof(FreeSpace));
        Notify(nameof(UsedPercent));
    }

    public string DiskLabel => $"本地磁盘  {Path.GetPathRoot(EffectiveDirectory)?.TrimEnd('\\')}";
    public string FreeSpace => GetDisk() is { } d ? $"剩余 {d.Free / 1073741824d:0.#} GB" : "暂时无法读取";
    public double UsedPercent => GetDisk() is { } d ? 100 * (1 - (double)d.Free / d.Total) : 0;
    private (long Free, long Total)? GetDisk()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(EffectiveDirectory)!);
            if (drive.IsReady && drive.TotalSize > 0) return (drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
        return null;
    }
}
