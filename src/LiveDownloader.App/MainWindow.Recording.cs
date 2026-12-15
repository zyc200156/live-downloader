using System.Windows;
using LiveDownloader.App.ViewModels;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App;

public partial class MainWindow
{
    private readonly HashSet<Task> _checks = [];
    private CancellationTokenSource? _check;
    private RecordingCandidate[] _candidates = [];
    private TaskCard[] _stopTargets = [];
    private bool _exitOnStop;
    private bool _stopAll;
    private bool _exitConfirmed;

    private void ShowBatchFilter()
    {
        if (Overlay.IsVisible || _closing || !Board.HasReady) return;
        var filter = new BatchFilter(Board.Pending);
        FilterPanel.DataContext = filter;
        DialogTitle.Text = $"批量筛选  ·  {filter.Rows.Count} 路待录制";
        ConfirmButton.Content = "应用筛选";
        OpenOverlay(FilterPanel);
        FilterPanel.HeightBox.Focus();
    }

    private void ApplyBatchFilter()
    {
        if (FilterPanel.DataContext is not BatchFilter filter) return;
        var (matched, retained, skipped) = filter.Apply(Board);
        CloseOverlay();
        NotifyUser($"已匹配 {matched} 路，{retained} 路保留原画质" + (skipped == 0 ? "" : $"，已跳过 {skipped} 路状态变化的任务"));
    }

    private async void ShowRecording(TaskCard? single)
    {
        if (Overlay.IsVisible || _closing || single is { CanRecord: false }) return;
        if (Recordings.Available == 0)
        {
            NotifyUser(Recordings.LimitMessage);
            return;
        }
        bool batch = single == null;
        IReadOnlyList<TaskCard> pending = single != null ? [single] : Board.Pending;
        if (pending.Count == 0) return;
        _candidates = pending.Take(Recordings.Available).Select(c => new RecordingCandidate(c)).ToArray();
        DialogTitle.Text = batch ? "批量录制选项" : "录制选项";
        ConfirmButton.Content = "正在复核…";
        RecordPanel.Reset(_candidates, pending.Count - _candidates.Length, Settings.EffectiveDirectory, batch,
            Settings.UseAuthorizedRoomTitle, Settings.DefaultDuration);
        OpenOverlay(RecordPanel);
        ConfirmButton.IsEnabled = false;
        CancelButton.Focus();
        using var check = new CancellationTokenSource();
        _check = check;
        var operation = Task.WhenAll(_candidates.Select(c => Recordings.CheckAsync(c, check.Token)));
        _checks.Add(operation);
        await operation;
        _checks.Remove(operation);
        if (_check != check || _closing) return;
        _check = null;
        RecordPanel.SetOptions(_candidates, Settings.DefaultContainer, batch);
        int count = _candidates.Count(c => c.Options?.CanStart == true);
        ConfirmButton.Content = batch && count > 0 ? $"开始 {count} 路" : "开始录制";
        ConfirmButton.IsEnabled = count > 0;
    }

    private void StartRecording()
    {
        List<(TaskCard Card, RecordingRequest Request)> ready = [];
        foreach (var candidate in _candidates.Where(c => c.Options?.CanStart == true))
        {
            var request = RecordPanel.CreateRequest(candidate, out var error);
            if (request == null) { ShowError(error!); return; }
            ready.Add((candidate.Card, request with { RetryOnDisconnect = Settings.RetryOnDisconnect }));
        }
        if (ready.Count == 0) return;
        if (ready.Count > Recordings.Available) { ShowError(Recordings.LimitMessage); return; }
        CloseOverlay();
        int started = 0;
        foreach (var item in ready)
            if (Recordings.Start(item.Card, item.Request)) started++;
        if (started < ready.Count) NotifyUser($"已开始 {started} 路，其他任务状态已变化，请重新检查。");
    }

    private void ShowStop(TaskCard[] targets, bool exit, bool all)
    {
        if (Overlay.IsVisible || _closing) return;
        _stopTargets = targets.Where(c => c.CanStop).ToArray();
        if (_stopTargets.Length == 0) { NotifyUser("录制正在收尾，请稍候。"); return; }
        _exitOnStop = exit;
        _stopAll = all;
        UpdateStopList();
        StopHint.Text = exit ? "确认后先保存已录内容，完成封装和校验后退出。仍在解析的任务会取消。" :
            all ? "只停止上面列出的录制。已录内容会保留，待录制和正在解析的任务不变。" :
            "确认后将保存已录内容，并在录制历史中显示结果。其他任务不受影响。";
        ConfirmButton.Content = exit ? "停止并退出" : all ? "确认全部取消" : "停止录制";
        OpenOverlay(StopPanel);
        CancelButton.Content = "继续录制";
        CancelButton.Focus();
    }

    private void UpdateStopList()
    {
        _stopTargets = _stopTargets.Where(c => c.CanStop).ToArray();
        if (_stopTargets.Length == 0) { CloseOverlay(); return; }
        DialogTitle.Text = _exitOnStop ? $"停止 {_stopTargets.Length} 路录制并退出？" :
            _stopAll ? $"取消全部 {_stopTargets.Length} 路录制？" : "停止这场录制？";
        StopItems.ItemsSource = _stopTargets;
    }

    private void ConfirmStop()
    {
        bool exit = _exitOnStop;
        Recordings.Stop(_stopTargets);
        CloseOverlay();
        if (exit)
        {
            _exitConfirmed = true;
            Close();
        }
    }

    private void ResetRecordingDialog()
    {
        if (_check != null) _ = _check.CancelAsync();
        _check = null;
        _candidates = [];
        _stopTargets = [];
        _exitOnStop = _stopAll = false;
        StopItems.ItemsSource = null;
        RecordPanel.Clear();
        FilterPanel.DataContext = null;
        StopPanel.Visibility = RecordPanel.Visibility = FilterPanel.Visibility = Visibility.Collapsed;
    }

    private void OnRecordingFinished(TaskCard card, RecordingResult result, bool saved)
    {
        if (_closing) return;
        if (card.TestKey is { } key && _signals.TryGetValue(key, out var signal)) signal.ClearDisconnect();
        if (_simulationTarget == card) CloseOverlay();
        if (result.ReachedEnd) Board.MarkEnded(card);
        if (StopPanel.IsVisible && _stopTargets.Contains(card)) UpdateStopList();
        Settings.NotifyFolder();
        NotifyUser(!saved ? $"{card.NumberText}  {result.Status}，历史写入失败，请检查保存目录。" :
            $"{card.NumberText}  {result.Status}  ·  {result.Message}  可在录制历史中查看。");
    }
}
