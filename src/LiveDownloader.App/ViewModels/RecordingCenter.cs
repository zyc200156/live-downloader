using System.Collections.ObjectModel;
using LiveDownloader.Core;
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
    private int _limit;

    public RecordingCenter(IRecorder recorder, HistoryStore store, int limit)
    {
        _recorder = recorder;
        _store = store;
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
    public Task Completion => Task.WhenAll(_jobs.Values.Select(job => job.Completion));
    public Task Loaded { get; }
    public bool HasWarning { get; private set; }
    public event Action<TaskCard, RecordingResult, bool>? Finished;
    public event Action? ActiveChanged;

    private async Task LoadAsync()
    {
        var (results, incomplete) = await Task.Run(_store.Load);
        foreach (var result in results) Entries.Add(new(result));
        HasWarning = incomplete;
        Notify(nameof(HasWarning));
    }

    public async Task CheckAsync(RecordingCandidate candidate, CancellationToken token)
    {
        try { candidate.Options = await _recorder.CheckAsync(candidate.Input, candidate.Format, token); }
        catch (Exception) { candidate.Options = RecordingOptions.Unavailable("无法核对录制条件，请稍后重新解析。"); }
    }

    public bool Start(TaskCard card, RecordingRequest request)
    {
        if (Available == 0 || !card.CanRecord || card.Input != request.Input ||
            card.Selected != request.Format || _jobs.ContainsKey(card)) return false;
        var job = new Session();
        _jobs.Add(card, job);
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
        try
        {
            result = await Task.Run(() => _recorder.RecordAsync(request, progress, job.Stop.Token));
        }
        catch (Exception)
        {
            result = new(Guid.NewGuid(), started, request.Title, request.Format.Label, null,
                RecordingOutcome.Interrupted, TimeSpan.Zero, 0, "未能完成录制，请检查本次保存目录。");
        }
        await Loaded;
        bool saved = await Task.Run(() => _store.TryAdd(result));
        // Different streams may finish in an order different from their start times.
        int position = 0;
        while (position < Entries.Count && Entries[position].Result.Started > result.Started) position++;
        Entries.Insert(position, new(result));
        if (!saved)
        {
            HasWarning = true;
            Notify(nameof(HasWarning));
        }
        _jobs.Remove(card);
        job.Stop.Dispose();
        card.SetRecording(null);
        NotifyCapacity();
        Finished?.Invoke(card, result, saved);
        ActiveChanged?.Invoke();
    }

    public void Stop(IEnumerable<TaskCard> targets)
    {
        foreach (var card in targets.ToArray())
        {
            if (!card.CanStop || !_jobs.TryGetValue(card, out var job)) continue;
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
