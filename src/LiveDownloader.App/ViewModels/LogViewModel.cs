using System.Collections.ObjectModel;
using System.Windows.Data;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.App.ViewModels;

public sealed class LogViewModel : NotifyBase
{
    private readonly SessionLog _session;
    private readonly ObservableCollection<LogEntry> _entries = [];
    private string _query = "";
    private int _level;
    private bool _exporting;
    private bool _follow = true;

    public LogViewModel(SessionLog session)
    {
        _session = session;
        Rows = new ListCollectionView(_entries) { Filter = Matches };
        Refresh();
    }

    public IReadOnlyList<string> Levels { get; } = ["全部级别", .. Enum.GetNames<LogLevel>()];
    public ListCollectionView Rows { get; }
    public bool Empty => Rows.IsEmpty;
    public string Summary => $"{Rows.Count:N0} / {_entries.Count:N0} 条";
    public bool CanExport => !_exporting && !Empty;
    public bool CanPreview => !_exporting;
    public string ActionLabel => _exporting ? "导出中…" : "导出日志";

    public bool Exporting
    {
        get => _exporting;
        set
        {
            if (!Set(ref _exporting, value)) return;
            Notify(nameof(CanExport));
            Notify(nameof(CanPreview));
            Notify(nameof(ActionLabel));
        }
    }

    public string Query
    {
        get => _query;
        set { if (Set(ref _query, value)) Refilter(); }
    }

    public int Level
    {
        get => _level;
        set { if (value >= 0 && value < Levels.Count && Set(ref _level, value)) Refilter(); }
    }

    public bool Follow
    {
        get => _follow;
        set { if (Set(ref _follow, value)) Notify(nameof(FollowLabel)); }
    }

    public string FollowLabel => Follow ? "暂停滚动" : "跟随最新";
    public string[] Filtered() => Rows.Cast<LogEntry>().Select(row => row.Line).ToArray();

    public bool Refresh()
    {
        var batch = _session.Since(_entries.Count);
        if (batch.Length == 0) return false;
        foreach (var entry in batch) _entries.Add(entry);
        NotifyCounts();
        return true;
    }

    private bool Matches(object row) =>
        row is LogEntry entry && entry.Matches(Level == 0 ? null : (LogLevel)(Level - 1), Query.Trim());

    private void Refilter()
    {
        Rows.Refresh();
        NotifyCounts();
    }

    private void NotifyCounts()
    {
        Notify(nameof(Empty));
        Notify(nameof(CanExport));
        Notify(nameof(Summary));
    }
}
