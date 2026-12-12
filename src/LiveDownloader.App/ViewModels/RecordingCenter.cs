using System.Collections.ObjectModel;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

/// <summary>UI-thread owner of the single recording and its completion, including the history write.</summary>
public sealed class RecordingCenter : NotifyBase
{
    private readonly IRecorder _recorder;
    private readonly HistoryStore _store;
    private CancellationTokenSource? _stop;
    public TaskCard? Active { get; private set; }
    public bool Busy => Active != null;
    public ObservableCollection<HistoryEntry> Entries { get; } = [];
    public Task Completion { get; private set; } = Task.CompletedTask;
    public Task Loaded { get; }
    public bool HasWarning { get; private set; }
    public event Action<TaskCard, RecordingResult, bool>? Finished;

    public RecordingCenter(IRecorder recorder, HistoryStore store)
    {
        _recorder = recorder;
        _store = store;
        Loaded = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var (results, incomplete) = await Task.Run(_store.Load);
        foreach (var result in results) Entries.Add(new(result));
        HasWarning = incomplete;
        Notify(nameof(HasWarning));
    }

    public Task<RecordingOptions> CheckAsync(TaskCard card, CancellationToken token) =>
        _recorder.CheckAsync(card.Input!, card.Selected!, token);

    public void Start(TaskCard card, RecordingRequest request)
    {
        if (Busy || !card.CanRecord) return;
        Active = card;
        _stop = new CancellationTokenSource();
        card.SetRecording(request);
        Notify(nameof(Busy));
        Completion = RunAsync(card, request, _stop);
    }

    private async Task RunAsync(TaskCard card, RecordingRequest request, CancellationTokenSource stop)
    {
        var progress = new Progress<RecordingProgress>(value =>
        {
            if (_stop == stop) card.UpdateProgress(value);
        });
        var started = DateTimeOffset.Now;
        RecordingResult result;
        try
        {
            result = await Task.Run(() => _recorder.RecordAsync(request, progress, stop.Token));
        }
        catch (Exception)
        {
            result = new(Guid.NewGuid(), started, request.Title, request.Format.Label, null,
                RecordingOutcome.Interrupted, TimeSpan.Zero, 0, "未能完成录制，请检查本次保存目录。");
        }
        await Loaded;
        bool saved = await Task.Run(() => _store.TryAdd(result));
        Entries.Insert(0, new(result));
        if (!saved)
        {
            HasWarning = true;
            Notify(nameof(HasWarning));
        }
        _stop = null;
        stop.Dispose();
        card.SetRecording(null);
        Active = null;
        Notify(nameof(Busy));
        Finished?.Invoke(card, result, saved);
    }

    public void Stop()
    {
        if (Active?.CanStop == true && _stop != null)
        {
            Active.MarkStopping();
            _ = _stop.CancelAsync();
        }
    }
}
