using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.App.ViewModels;

/// <summary>All list and card changes are made on the UI dispatcher.</summary>
public sealed class TaskBoard : NotifyBase
{
    private readonly IStreamProbe _probe;
    private readonly SessionLog? _log;
    private readonly Func<int> _defaultHeight;
    private readonly SemaphoreSlim _slots;
    private readonly ObservableCollection<TaskCard> _cards = [];
    private readonly HashSet<Task> _pending = [];
    private int _next;
    private TaskGroup _filter;
    public const int MaxTasks = 200;

    public TaskBoard(IStreamProbe probe, Func<int> defaultHeight, int concurrency = 2, SessionLog? log = null)
    {
        _probe = probe;
        _log = log;
        _defaultHeight = defaultHeight;
        _slots = new SemaphoreSlim(concurrency, concurrency);
        Cards = new(_cards);
        View = new ListCollectionView(_cards) { Filter = Matches };
    }

    public ReadOnlyObservableCollection<TaskCard> Cards { get; }
    public event Action<string>? TestRemoved;
    public ICollectionView View { get; }
    public int AllCount => Cards.Count;
    public int BusyCount => Cards.Count(c => c.IsBusy);
    public int ReadyCount => Cards.Count(c => c.Group == TaskGroup.Ready);
    public int RecordingCount => Cards.Count(c => c.IsRecording);
    public bool HasRecordings => RecordingCount > 0;
    public bool HasReady => ReadyCount > 0;
    public IReadOnlyList<TaskCard> Pending => Cards.Where(c => c.CanRecord).ToArray();
    public int AttentionCount => AllCount - BusyCount - ReadyCount - RecordingCount;
    public bool IsEmpty => Cards.Count == 0;
    public bool IsFilterEmpty => !IsEmpty && View.IsEmpty;
    public bool HasBusy => BusyCount > 0;
    public string Summary => IsEmpty ? "等待添加链接" : $"待录制 {ReadyCount}    ·    需处理 {AttentionCount}";
    public void RecordingsChanged() => Refresh();
    public TaskGroup Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value)) Refresh(filterChanged: true); }
    }

    public string? Add(string text, SiteAccount? account = null)
    {
        var lines = LinkInput.Lines(text);
        if (lines.Length == 0) return "请先粘贴直播链接。";
        if (lines.Length > LinkInput.MaxBatch) return $"每次最多添加 {LinkInput.MaxBatch} 条链接，请分批添加。";
        if (AllCount + lines.Length > MaxTasks) return $"最多保留 {MaxTasks} 个任务，请先移除不需要的任务。";

        Filter = TaskGroup.All;
        foreach (string line in lines)
        {
            var card = new TaskCard(++_next) { ChoiceConfirmed = RecordingsChanged };
            _cards.Add(card);
            Start(card, line, account);
        }
        Refresh();
        return null;
    }

    public void Retry(TaskCard card)
    {
        if (card.CanRetry && card.EditValue is { } url) Start(card, url, card.Input?.Account, keepChoice: true);
    }

    public void Edit(TaskCard card, string value, SiteAccount? account = null)
    {
        if (!card.IsBusy && !card.IsRecording)
        {
            Start(card, value, account);
            if (card.TestKey != null && card.Input?.Key != card.TestKey)
            {
                TestRemoved?.Invoke(card.TestKey);
                card.TestKey = null;
            }
        }
    }

    public void MarkEnded(TaskCard card)
    {
        card.MarkEnded();
        Refresh();
    }

    public void InvalidateAccounts()
    {
        bool changed = false;
        foreach (var card in Cards)
        {
            if (card.IsRecording || card.IsBusy || card.State is ProbeState.Duplicate or ProbeState.LoginRequired ||
                card.Input?.AuthorizationError is not { } problem) continue;
            card.Apply(new(ProbeState.LoginRequired, problem));
            _log?.ForTask(card.Number).Parsed(card.State);
            changed = true;
        }
        if (changed) Refresh();
    }

    private void Start(TaskCard card, string line, SiteAccount? account, bool keepChoice = false)
    {
        if (!_cards.Contains(card) || card.Operation != null || card.IsRecording) return;
        LinkInput.TryCreate(line, out var input);
        if (input != null && account != null) input = input.WithAccount(account);
        card.Reset(input, line, _defaultHeight(), keepChoice);
        if (input == null)
            card.Apply(StreamInfo.Invalid);
        else if (input.AuthorizationError is { } problem)
            card.Apply(new(ProbeState.LoginRequired, problem));
        else if (_cards.FirstOrDefault(c => c != card && c.State != ProbeState.Duplicate && c.Input?.AuthorizationError == null &&
                 c.Input?.Key == input.Key) is { } existing)
            card.Apply(new(ProbeState.Duplicate, $"与任务 {existing.NumberText} 重复，本次没有再次请求该链接。"));
        else
        {
            var operation = new CancellationTokenSource();
            card.Operation = operation;
            card.Completion = RunAsync(card, input, operation);
            _pending.Add(card.Completion);
            _ = ForgetAfterExitAsync(card.Completion);
        }
        if (card.State is ProbeState.Duplicate or ProbeState.Invalid or ProbeState.LoginRequired) _log?.ForTask(card.Number).Parsed(card.State);
        Refresh();
    }

    private async Task RunAsync(TaskCard card, LinkInput input, CancellationTokenSource operation)
    {
        var token = operation.Token;
        StreamInfo result;
        try
        {
            await _slots.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                card.Apply(new(ProbeState.Running, "正在读取直播信息和可用画质…"));
                Refresh();
                var channel = _log?.ForTask(card.Number) ?? default;
                channel.Parsed(ProbeState.Running);
                result = await Task.Run(() => _probe.InspectCardAsync(input, token, channel), token);
            }
            finally { _slots.Release(); }
        }
        catch (OperationCanceledException) { result = StreamInfo.Cancelled; }
        catch (Exception) { result = StreamInfo.Failed; }

        if (card.Operation == operation)
        {
            card.Operation = null;
            card.Apply(token.IsCancellationRequested ? StreamInfo.Cancelled : result);
            _log?.ForTask(card.Number).Parsed(card.State, card.Formats.Count);
            Refresh();
        }
        operation.Dispose();
    }

    public void Cancel(TaskCard card)
    {
        if (card.Operation is not { } op) return;
        card.Operation = null;
        _ = op.CancelAsync();
        card.Apply(StreamInfo.Cancelled);
        _log?.ForTask(card.Number).Parsed(ProbeState.Cancelled);
        Refresh();
    }

    public void CancelAll()
    {
        foreach (var card in Cards.Where(c => c.IsBusy).ToArray()) Cancel(card);
    }

    private async Task ForgetAfterExitAsync(Task process)
    {
        try { await process; }
        finally { _pending.Remove(process); }
    }

    public Task WaitForIdleAsync() => Task.WhenAll(_pending.ToArray());

    public void Remove(TaskCard card)
    {
        if (card.IsRecording) return;
        Cancel(card);
        card.ChoiceConfirmed = null;
        _cards.Remove(card);
        if (card.TestKey != null) TestRemoved?.Invoke(card.TestKey);
        Refresh();
    }

    private bool Matches(object item) => item is TaskCard card && (Filter == TaskGroup.All || card.Group == Filter);

    private void Refresh(bool filterChanged = false)
    {
        if (filterChanged || Filter != TaskGroup.All) View.Refresh();
        Notify(string.Empty);
    }
}
