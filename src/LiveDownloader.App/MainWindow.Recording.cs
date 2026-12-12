using System.Windows;
using System.Net.Sockets;
using LiveDownloader.App.ViewModels;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App;

public partial class MainWindow
{
    private readonly HashSet<Task> _checks = [];
    private CancellationTokenSource? _check;
    private TaskCard? _target;
    private bool _exitOnStop;
    private bool _exitConfirmed;
    private TestSignal? _signal;

    private async void ReleaseSignal()
    {
        var previous = _signal;
        _signal = null;
        if (previous != null) await previous.DisposeAsync();
    }

    private void AddSignal(object sender, RoutedEventArgs e)
    {
        var existing = Board.Cards.FirstOrDefault(card => card.TestKey != null && card.Input?.Key == card.TestKey);
        if (existing?.IsRecording == true)
        {
            ShowError("本机测试直播正在录制，请先完成本次录制。");
            return;
        }
        if (existing == null && Board.AllCount >= TaskBoard.MaxTasks)
        {
            ShowError("请先移除不需要的任务。");
            return;
        }
        TestSignal sample;
        try { sample = new TestSignal(Path.Combine(AppContext.BaseDirectory, "tools", "test-signal.zip")); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or SocketException)
        {
            ShowError("无法启动本机测试直播。请完整解压验证包，并检查本机回环连接。");
            return;
        }

        if (existing != null) Board.Remove(existing);
        _signal = sample;
        Board.Add(sample.Link);
        var added = Board.Cards[^1];
        added.TestKey = added.Input!.Key;
        TaskPage.ShowAdded(added, Board.AllCount - 1);
        CloseOverlay();
    }

    private async void ShowRecording(TaskCard card)
    {
        if (!card.CanRecord || Overlay.IsVisible || _closing) return;
        if (Recordings.Active is { } active)
        {
            NotifyUser($"任务 {active.NumberText} 正在录制。单路版本同一时间只能录制一场。");
            return;
        }
        _target = card;
        DialogTitle.Text = "录制选项";
        ConfirmButton.Content = "开始录制";
        RecordPanel.Reset(card, Settings.EffectiveDirectory);
        OpenOverlay(RecordPanel);
        ConfirmButton.IsEnabled = false;
        CancelButton.Focus();
        using var check = new CancellationTokenSource();
        _check = check;
        var pending = CheckOptionsAsync(card, check.Token);
        _checks.Add(pending);
        var options = await pending;
        _checks.Remove(pending);
        if (_check != check || _closing) return;
        _check = null;
        RecordPanel.SetOptions(options, Settings.DefaultContainer);
        ConfirmButton.IsEnabled = options.CanStart;
    }

    private async Task<RecordingOptions> CheckOptionsAsync(TaskCard card, CancellationToken token)
    {
        try { return await Recordings.CheckAsync(card, token); }
        catch (Exception) { return RecordingOptions.Unavailable("无法核对录制条件，请稍后重新解析。"); }
    }

    private void StartRecording()
    {
        if (_target is not { } card) return;
        var request = RecordPanel.CreateRequest(card, out var error);
        if (request == null)
        {
            ShowError(error!);
            return;
        }
        CloseOverlay();
        Recordings.Start(card, request);
    }

    private void ShowStop(TaskCard card, bool exit)
    {
        if (!card.CanStop || card != Recordings.Active) return;
        _target = card;
        _exitOnStop = exit;
        DialogTitle.Text = exit ? "停止录制并退出？" : "停止这场录制？";
        StopTitle.Text = $"{card.NumberText}    {card.Title}";
        StopHint.Text = exit ? "确认后先保存已录内容，完成封装和校验后退出。仍在解析的任务会取消。" :
            "确认后将保存已录内容，并在录制历史中显示结果。其他任务不受影响。";
        StopPanel.DataContext = card;
        ConfirmButton.Content = exit ? "停止并退出" : "停止录制";
        OpenOverlay(StopPanel);
        CancelButton.Content = "继续录制";
        CancelButton.Focus();
    }

    private void ConfirmStop()
    {
        bool exit = _exitOnStop;
        if (_target == Recordings.Active) Recordings.Stop();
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
        _target = null;
        _exitOnStop = false;
        StopPanel.DataContext = null;
        RecordPanel.DataContext = null;
        StopPanel.Visibility = RecordPanel.Visibility = Visibility.Collapsed;
    }

    private void OnRecordingFinished(TaskCard card, RecordingResult result, bool saved)
    {
        if (_closing) return;
        if (result.ReachedEnd) Board.MarkEnded(card);
        if (StopPanel.IsVisible) CloseOverlay();
        Settings.NotifyFolder();
        NotifyUser(!saved ? $"{result.Status}，历史写入失败，请检查保存目录。" :
            $"{result.Status}  ·  {result.Message}  可在录制历史中查看。");
    }
}
