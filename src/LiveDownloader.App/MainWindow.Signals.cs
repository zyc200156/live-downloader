using System.Net.Sockets;
using System.Windows;
using LiveDownloader.App.ViewModels;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App;

public partial class MainWindow
{
    private readonly Dictionary<string, TestSignal> _signals = [];
    private TestSignalLibrary? _library;
    private CancellationTokenSource? _openingSignals;

    private TaskCard? _simulationTarget;

    private void ShowSimulation(TaskCard card)
    {
        if (Overlay.IsVisible || _closing || !card.CanSimulate) return;
        _simulationTarget = card;
        DialogTitle.Text = $"模拟断线  ·  {card.NumberText}";
        DropDuration.SelectedIndex = 0;
        DropHint.Text = card.RetryEnabled
            ? "短时断线后将自动重试并继续录制。持续断线会耗尽 3 次重试，可到历史页尝试恢复片段。"
            : "这路录制未启用自动重试。两种测试都会中断录制，并保留已录片段。";
        ConfirmButton.Content = "开始测试";
        OpenOverlay(DropPanel);
        DropDuration.Focus();
    }

    private void SimulateDisconnect()
    {
        var target = _simulationTarget;
        bool prolonged = DropDuration.SelectedIndex == 1;
        CloseOverlay();
        if (target is not { CanSimulate: true, TestKey: { } key } || !_signals.TryGetValue(key, out var signal) ||
            !signal.SimulateDisconnect(prolonged))
        {
            NotifyUser("测试任务已变化，请等待录制恢复后再试。");
            return;
        }
        Session.ForTask(target.Number).TestDrop(prolonged);
        NotifyUser($"{target.NumberText}  已模拟断线，可在「运行日志」查看结果。");
    }

    private async void ReleaseSignal(string key)
    {
        if (!_signals.Remove(key, out var previous)) return;
        if (_signals.Count == 0) _library = null;
        await previous.DisposeAsync();
    }

    private async void AddSignal(object sender, RoutedEventArgs e)
    {
        if (AccountBox.SelectedItem is not AccountChoice choice || choice.Account is { IsSample: false } ||
            choice.Account is { Available: false })
        {
            ShowError("创建测试直播时请选「仅公开内容」或有效的本机测试账号。");
            return;
        }
        bool demo = sender == DouyinDemoButton;
        if (demo && choice.Account != null)
        {
            ShowError("抖音离线样例不使用账号，请选择「仅公开内容」。");
            return;
        }
        int count = sender == GroupSignalButton ? 3 : 1;
        if (_signals.Count + count > Preferences.MaxRecordings || Board.AllCount + count > ViewModels.TaskBoard.MaxTasks)
        {
            ShowError("最多保留 6 路本机测试直播。请先移除不需要的任务。");
            return;
        }

        using var opening = new CancellationTokenSource();
        _openingSignals = opening;
        SignalPanel.IsEnabled = QuickImport.IsEnabled = LinkBox.IsEnabled = AccountBox.IsEnabled = ConfirmButton.IsEnabled = false;
        List<TestSignal> group = [];
        try
        {
            string sample = Path.Combine(AppContext.BaseDirectory, "tools", "test-signal.zip");
            var library = _library ?? await Task.Run(() => new TestSignalLibrary(sample));
            if (opening.IsCancellationRequested || _closing) return;
            // The third channel lacks the higher rendition so the no-match case is reproducible.
            for (int i = 0; i < count; i++)
                group.Add(new TestSignal(library, demo || count == 3 && i < 2, choice.Account, demo));
            int start = Board.AllCount;
            if (Board.Add(string.Join('\n', group.Select(s => s.Link)), choice.Account) is { } error)
            {
                ShowError(error);
                return;
            }
            _library = library;
            for (int i = 0; i < group.Count; i++)
            {
                var card = Board.Cards[start + i];
                card.TestKey = card.Input!.Key;
                _signals.Add(card.TestKey, group[i]);
            }
            group.Clear();
            TaskPage.ShowAdded(null, start);
            CloseOverlay();
        }
        catch (InvalidOperationException)
        {
            if (!opening.IsCancellationRequested) ShowError("测试授权已变化或已过期，请重新选择账号。");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or SocketException)
        {
            if (!opening.IsCancellationRequested)
                ShowError("无法启动本机测试直播。请完整解压验证包，并检查本机回环连接。");
        }
        finally
        {
            if (_openingSignals == opening) ResetSignals();
            foreach (var signal in group) await signal.DisposeAsync();
        }
    }

    private void ResetSignals()
    {
        if (_openingSignals == null) return;
        _openingSignals.Cancel();
        _openingSignals = null;
        SignalPanel.IsEnabled = QuickImport.IsEnabled = LinkBox.IsEnabled = AccountBox.IsEnabled = ConfirmButton.IsEnabled = true;
    }
}
