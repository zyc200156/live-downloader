using System.Net.Sockets;
using System.Windows;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App;

public partial class MainWindow
{
    private readonly Dictionary<string, TestSignal> _signals = [];
    private TestSignalLibrary? _library;
    private CancellationTokenSource? _openingSignals;

    private async void ReleaseSignal(string key)
    {
        if (!_signals.Remove(key, out var previous)) return;
        if (_signals.Count == 0) _library = null;
        await previous.DisposeAsync();
    }

    private async void AddSignal(object sender, RoutedEventArgs e)
    {
        int count = sender == GroupSignalButton ? 3 : 1;
        if (_signals.Count + count > Preferences.MaxRecordings || Board.AllCount + count > ViewModels.TaskBoard.MaxTasks)
        {
            ShowError("最多保留 6 路本机测试直播。请先移除不需要的任务。");
            return;
        }

        using var opening = new CancellationTokenSource();
        _openingSignals = opening;
        SignalPanel.IsEnabled = LinkBox.IsEnabled = ConfirmButton.IsEnabled = false;
        List<TestSignal> group = [];
        try
        {
            string sample = Path.Combine(AppContext.BaseDirectory, "tools", "test-signal.zip");
            var library = _library ?? await Task.Run(() => new TestSignalLibrary(sample));
            if (opening.IsCancellationRequested || _closing) return;
            // The third channel lacks the higher rendition so the no-match case is reproducible.
            for (int i = 0; i < count; i++) group.Add(new TestSignal(library, count == 3 && i < 2));
            int start = Board.AllCount;
            if (Board.Add(string.Join('\n', group.Select(s => s.Link))) is { } error)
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
        SignalPanel.IsEnabled = LinkBox.IsEnabled = ConfirmButton.IsEnabled = true;
    }
}
