using System.Collections.ObjectModel;
using LiveDownloader.Core;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

/// <summary>The UI dispatcher reserves each slot before starting work and releases it after finalization.</summary>
public sealed class RecordingCenter : NotifyBase
{
    private sealed class Session
    {
        public CancellationTokenSource Stop { get; } = new();
        public Task Completion { get; set; } = Task.CompletedTask;
    }

    private readonly Dictionary<TaskCard, Session> _jobs = [];
    private readonly IRecorder _recorder;
    private readonly HistoryStore _store;
    private readonly SessionLog _log;
    private readonly FragmentRecovery _recovery;
    private CancellationTokenSource? _recovering;
    private Task _recoveryWork = Task.CompletedTask;
    private Task _clearWork = Task.CompletedTask;
    private int _limit;

    public RecordingCenter(IRecorder recorder, HistoryStore store, int limit, SessionLog? log = null)
    {
        _recorder = recorder;
        _store = store;
        _log = log ?? new();
        _recovery = (recorder as Recorder)?.Recovery ?? new FragmentRecovery(Path.Combine(AppContext.BaseDirectory, "tools"));
        Limit = limit;
        Loaded = LoadAsync();
    }

    public int Limit
    {
        get => _limit;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, Preferences.MaxRecordings);
            if (Set(ref _limit, value)) NotifyCapacity();
        }
    }

    public int Count => _jobs.Count;
    public bool Busy => Count > 0;
    public int Available => Math.Max(0, Limit - Count);
    public string Summary => $"并发  {Count} / {Limit}";
    public string LimitMessage => $"当前正在处理 {Count} 路，并发上限为 {Limit} 路。请等名额空出或在偏好设置中提高上限。";
    public TaskCard[] Stoppable => _jobs.Keys.Where(card => card.CanStop).OrderBy(card => card.Number).ToArray();
    public ObservableCollection<HistoryEntry> Entries { get; } = [];
    public Task Completion => Task.WhenAll(_jobs.Values.Select(job => job.Completion).Append(_recoveryWork).Append(_clearWork));
    public bool Recovering => _recovering != null;
    public bool Clearing { get; private set; }
    public bool CanChangeHistory => !Clearing && !Recovering;
    public event Action<string>? ClearFinished;
    public event Action<string>? RecoveryFinished;
    public Task Loaded { get; }
    public bool HasWarning { get; private set; }
    public event Action<TaskCard, RecordingResult, bool>? Finished;
    public event Action? ActiveChanged;

    private async Task LoadAsync()
    {
        var (results, incomplete) = await Task.Run(_store.Load);
        foreach (var result in results) Entries.Add(new(result));
        HasWarning = incomplete;
        if (incomplete) _log.ForTask().HistoryWarning();
        Notify(nameof(HasWarning));
    }

    public async Task CheckAsync(RecordingCandidate candidate, CancellationToken token)
    {
        var channel = _log.ForTask(candidate.Card.Number);
        try { candidate.Options = await _recorder.CheckAsync(candidate.Input, candidate.Format, token, channel); }
        catch (Exception) { candidate.Options = RecordingOptions.Unavailable("无法核对录制条件，请稍后重新解析。"); }
        channel.Checked(candidate.Options.CanStart);
    }

    public bool Start(TaskCard card, RecordingRequest request)
    {
        if (Available == 0 || !card.CanRecord || card.Input != request.Input ||
            card.Selected != request.Format || _jobs.ContainsKey(card)) return false;
        var job = new Session();
        _jobs.Add(card, job);
        request = request with { Log = _log.ForTask(card.Number) };
        card.SetRecording(request);
        job.Completion = RunAsync(card, request, job);
        NotifyCapacity();
        ActiveChanged?.Invoke();
        return true;
    }

    private async Task RunAsync(TaskCard card, RecordingRequest request, Session job)
    {
        var progress = new Progress<RecordingProgress>(value =>
        {
            if (_jobs.GetValueOrDefault(card) == job) card.UpdateProgress(value);
        });
        var started = DateTimeOffset.Now;
        RecordingResult result;
        bool saved;
        await Loaded;
        try
        {
            (result, saved) = await Task.Run(() => _store.RecordAsync(_recorder, request, progress, job.Stop.Token));
        }
        catch (Exception)
        {
            result = new(Guid.NewGuid(), started, request.Title, request.Format.Label, null,
                RecordingOutcome.Interrupted, TimeSpan.Zero, 0, "未能完成录制，请检查本次保存目录。");
            saved = await Task.Run(() => _store.TryAdd(result));
        }
        AddHistory(result, saved);
        _jobs.Remove(card);
        job.Stop.Dispose();
        card.SetRecording(null);
        NotifyCapacity();
        Finished?.Invoke(card, result, saved);
        ActiveChanged?.Invoke();
    }

    private void AddHistory(RecordingResult result, bool saved)
    {
        // Different streams may finish in an order different from their start times.
        int position = 0;
        while (position < Entries.Count && Entries[position].Result.Started > result.Started) position++;
        Entries.Insert(position, new(result));
        if (!saved)
        {
            HasWarning = true;
            _log.ForTask().HistoryWarning();
            Notify(nameof(HasWarning));
        }
    }

    public bool ClearHistory(IReadOnlyList<HistoryEntry> selection)
    {
        if (!CanChangeHistory || selection.Count == 0) return false;
        var current = Entries.ToHashSet(ReferenceEqualityComparer.Instance);
        var targets = selection.ToArray();
        if (targets.Any(item => !current.Remove(item))) return false;
        Clearing = true;
        Notify(nameof(Clearing));
        Notify(nameof(CanChangeHistory));
        _clearWork = ClearHistoryAsync(targets);
        return true;
    }

    private async Task ClearHistoryAsync(HistoryEntry[] targets)
    {
        int removed = 0;
        try
        {
            var completed = await Task.Run(() => targets.Where(item => _store.TryClear(item.Result))
                .ToHashSet(ReferenceEqualityComparer.Instance));
            // Recordings may have completed during the dialog or disk operation. Keep new rows.
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                if (!completed.Contains(Entries[i])) continue;
                Entries.RemoveAt(i);
                removed++;
            }
        }
        finally
        {
            Clearing = false;
            Notify(nameof(Clearing));
            Notify(nameof(CanChangeHistory));
        }
        int failed = targets.Length - removed;
        ClearFinished?.Invoke(failed == 0
            ? $"已清除 {removed} 条历史，录像和片段均已保留"
            : $"已清除 {removed} 条，{failed} 条未清除。请检查文件占用和权限，或重启后重试。录像和片段均已保留。");
    }

    public bool Recover(HistoryEntry entry, string directory)
    {
        if (!CanChangeHistory || !entry.CanRecover || !Entries.Contains(entry)) return false;
        _recovering = new();
        Notify(nameof(Recovering));
        Notify(nameof(CanChangeHistory));
        _recoveryWork = RecoverAsync(entry, directory, _recovering.Token);
        return true;
    }

    public void CancelRecovery() => _recovering?.Cancel();

    private async Task RecoverAsync(HistoryEntry entry, string directory, CancellationToken token)
    {
        string message;
        try
        {
            var result = await Task.Run(() => _recovery.RecoverAsync(entry.Result, directory, _log.ForTask(), token));
            message = result.Message;
            if (result.Recording is { } recovered)
            {
                bool saved = await Task.Run(() => _store.TryAdd(recovered));
                AddHistory(recovered, saved);
                if (!saved) message = "恢复文件已保存，但历史写入失败。请检查恢复目录。";
            }
        }
        catch (Exception) { message = "未能完成片段恢复，请检查文件与保存目录。"; }
        finally
        {
            _recovering?.Dispose();
            _recovering = null;
            Notify(nameof(Recovering));
            Notify(nameof(CanChangeHistory));
        }
        RecoveryFinished?.Invoke(message);
    }

    public void Stop(IEnumerable<TaskCard> targets)
    {
        foreach (var card in targets.ToArray())
        {
            if (!card.CanStop || !_jobs.TryGetValue(card, out var job)) continue;
            _log.ForTask(card.Number).Stopping();
            card.MarkStopping();
            _ = job.Stop.CancelAsync();
        }
        ActiveChanged?.Invoke();
    }

    private void NotifyCapacity()
    {
        Notify(nameof(Count));
        Notify(nameof(Busy));
        Notify(nameof(Available));
        Notify(nameof(Summary));
    }
}
