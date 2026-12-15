using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static class MultiWindowChecks
{
    private sealed class ControlledRecorder : IRecorder
    {
        internal ConcurrentDictionary<string, RecordingRequest> Started { get; } = new();
        internal TaskCompletionSource FailThird { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Mixed { get; set; } = true;
        internal bool DelayChecks { get; set; }

        public async Task<RecordingOptions> CheckAsync(LinkInput input, StreamFormat format, CancellationToken cancellation)
        {
            if (DelayChecks) await Task.Delay(Timeout.Infinite, cancellation);
            string path = input.Address.AbsolutePath;
            if (Mixed && path == "/2") return RecordingOptions.Unavailable("直播已经结束。");
            if (Mixed && path == "/3") return new(true, null, false, "从当前开始。");
            return new(true, path, true, "支持回看。");
        }

        public async Task<RecordingResult> RecordAsync(RecordingRequest request, IProgress<RecordingProgress> progress,
            CancellationToken stop)
        {
            string path = request.Input.Address.AbsolutePath;
            if (!Started.TryAdd(path, request)) throw new InvalidOperationException();
            var now = DateTimeOffset.Now;
            progress.Report(new(RecordingPhase.Recording, TimeSpan.FromSeconds(10), 1_300_000));
            var cancelled = Task.Delay(Timeout.Infinite, stop);
            if (path == "/3" && await Task.WhenAny(FailThird.Task, cancelled) == FailThird.Task)
                throw new IOException("simulated failure");
            try { await cancelled; } catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            return new(Guid.NewGuid(), now, request.Title, request.Format.Label, null, RecordingOutcome.Stopped,
                TimeSpan.Zero, 0, "停止。");
        }
    }

    public static async Task RunAsync(string root, string? snapshots)
    {
        var store = new PreferenceStore(Path.Combine(root, "multi", "preferences.json"));
        Assert.True(store.TrySave(new(root, 0, RecordingLimit: 3, DefaultDuration: new TimeSpan(26, 5, 7)), out _), "test profile");
        var service = new ControlledRecorder();
        var probe = new FakeProbe((input, _) => Task.FromResult(new StreamInfo(ProbeState.Live, "",
            "现场测试 " + input.Address.AbsolutePath[1..], "本地频道", Formats:
            [
                new("high", null, 1920, 1080, 59.94, "", "H.264", "HLS", 1, 5000),
                new("low", null, 1280, 720, 30, "", "H.264", "HLS", 0, 2100)
            ])));
        var window = CreateWindow(store, probe, service);
        var view = Find<TaskView>(window, "TaskPage");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var overlay = Find<Grid>(window, "Overlay");
        var stopItems = Find<ItemsControl>(window, "StopItems");
        var center = window.Recordings;
        var board = window.Board;
        var cards = board.Cards;
        board.Add(string.Join('\n', Enumerable.Range(1, 7).Select(n => "https://demo.test/" + n)));
        await board.WaitForIdleAsync();
        await Settle();
        var start = Find<Button>(view, "StartAllButton");
        var stop = Find<Button>(view, "StopAllButton");
        void CheckDefault() => Assert.True(Find<RadioButton>(panel, "Timed").IsChecked == true &&
            Find<TextBox>(panel, "Hours").Text == "26" && Find<TextBox>(panel, "Minutes").Text == "5" &&
            Find<TextBox>(panel, "Seconds").Text == "7", "recording defaults apply before review");
        Click(ActionButton(view, cards[0], "RecordButton"));
        await RequireStartAsync(panel, confirm, "timed single");
        CheckDefault();
        Find<RadioButton>(panel, "UntilEnd").IsChecked = true;
        Click(cancel);
        service.DelayChecks = true;
        Click(start);
        CheckDefault();
        Find<TextBox>(panel, "Hours").Text = "2";
        Assert.True(!confirm.IsEnabled, "no start until all checks complete");
        Click(cancel);
        service.DelayChecks = false;
        Click(ActionButton(view, cards[1], "RecordButton"));
        string? rejection = null;
        try { await RequireStartAsync(panel, confirm, "ended signal"); }
        catch (InvalidOperationException error) { rejection = error.Message; }
        Assert.Equal("ended signal: 直播已经结束。", rejection, "report a finished but rejected single check");
        Assert.True(!confirm.IsEnabled && !center.Busy && cards[1].CanRecord, "rejection keeps the task pending");
        Click(cancel);
        Click(start);
        await RequireStartAsync(panel, confirm, "preflight retry");
        await Settle();
        Assert.Equal(3, Find<ItemsControl>(panel, "BatchItems").Items.Count, "reviews only available slots");
        Assert.Equal("开始 2 路", confirm.Content, "one unavailable");
        Assert.True(!Find<RadioButton>(panel, "Beginning").IsEnabled && !Find<RadioButton>(panel, "Mp4").IsEnabled,
            "shared options must be compatible with all candidates");
        CheckDefault();
        Capture(window, snapshots, "mixed-preflight");
        Click(confirm);
        await Until(() => service.Started.Count == 2, "eligible starts");
        Assert.True(service.Started.Values.All(request => request.Limit == new TimeSpan(26, 5, 7)),
            "both accepted candidates use the saved duration");
        Assert.Passed("single and batch recording duration, temporary override isolation and accepted candidates");
        Assert.True(cards[0].IsRecording && cards[2].IsRecording && cards[1].CanRecord && cards[3].CanRecord,
            "never substitute a different candidate");
        Assert.True(!center.Start(cards[0], service.Started["/1"]), "cannot double-start one card");
        await Settle();
        Click(ActionButton(view, cards[0], "StopButton"));
        Assert.Equal(1, stopItems.Items.Count, "single target");
        service.FailThird.TrySetResult();
        await Until(() => center.Count == 1, "one failure releases its own slot");
        Assert.True(overlay.IsVisible && stopItems.Items[0] == cards[0] && cards[0].CanStop &&
            center.Entries.Single().Incomplete, "unrelated failure leaves stop dialog and other recording intact");
        Click(cancel);
        Assert.Equal(2, center.Available, "slot reclaimed without automatic start");
        Assert.Passed("cancelled and mixed preflight, overflow, no replacement, duplicate start, isolated failure");

        async Task SaveLimit(int limit)
        {
            Find<RadioButton>(window, "ShowSettings").IsChecked = true;
            var settings = Find<SettingsView>(window, "SettingsPage");
            int previous = center.Limit;
            Find<ComboBox>(settings, "LimitBox").SelectedItem = limit;
            await Settle();
            Assert.Equal(previous, center.Limit, "unsaved limit has no effect");
            Click(Find<Button>(settings, "SaveButton"));
            Assert.Equal(limit, center.Limit, "applied limit");
            Find<RadioButton>(window, "ShowTasks").IsChecked = true;
            await Settle();
        }

        service.Mixed = false;
        board.Remove(cards[2]);
        board.Add("https://demo.test/8");
        await board.WaitForIdleAsync();
        await SaveLimit(6);
        Click(start);
        await RequireStartAsync(panel, confirm, "remaining five slots");
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Click(confirm);
        await Until(() => service.Started.Count == 7, "six simultaneous tasks plus a prior failure");
        Assert.True(center.Count == 6 && board.RecordingCount == 6 && board.ReadyCount == 1 &&
            board.AttentionCount == 0 && cards[^1].CanRecord, "6 + 1");
        foreach (string path in new[] { "/2", "/4", "/5", "/6", "/7" })
            Assert.Equal(path, service.Started[path].BeginningId, "each request carries its own opening");
        await SaveLimit(2);
        Assert.True(center.Count == 6 && center.Available == 0, "lower limit preserves existing recordings");
        Click(start);
        Assert.True(!overlay.IsVisible && Find<TextBlock>(window, "ToastText").Text.Contains("上限为 2 路"), "limit feedback");
        Find<RadioButton>(view, "RecordingTab").IsChecked = true;
        Assert.Equal(6, board.View.Cast<TaskCard>().Count(), "recording filter");
        Click(Find<Button>(view, "BatchButton"));
        var filter = (BatchFilter)Find<BatchFilterPanel>(window, "FilterPanel").DataContext;
        Assert.Equal(1, filter.Rows.Count, "active jobs excluded from pending batch");
        filter.Height = filter.Heights.Single(c => c.Value == 720);
        Click(confirm);
        Assert.True(cards[^1].Selected?.Height == 720 && cards.Take(6).All(c => c.Selected?.Height == 1080),
            "filter cannot change active streams");
        Click(stop);
        await Settle();
        Assert.Equal(6, stopItems.Items.Count, "all live jobs listed");
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Capture(window, snapshots, "six-stop-min");
        Assert.True(Find<ScrollViewer>(window, "DialogBody").ScrollableHeight > 0 && confirm.IsVisible,
            "all targets scroll, actions stay reachable");
        Click(cancel);
        Assert.Equal(6, center.Stoppable.Length, "dismiss all leaves every job running");
        window.Close();
        Assert.Equal(6, stopItems.Items.Count, "exit lists active recordings only");
        Click(confirm);
        await Until(() => !window.IsVisible, "wait for every recording on exit");
        Assert.True(!center.Busy && cards[^1].CanRecord && center.Entries.Count == 7 &&
            center.Entries.Count(e => e.Stopped) == 6 && store.Load(out _).RecordingLimit == 2,
            "cleanup and history after multi-exit");
        Assert.Passed("6 concurrent sessions, per-stream opening, live limit changes, pending-only filtering and clean exit");
        await CheckLargePreviewAsync(store, probe);
    }

    private static async Task CheckLargePreviewAsync(PreferenceStore store, IStreamProbe probe)
    {
        var window = CreateWindow(store, probe);
        var board = window.Board;
        for (int i = 0; i < TaskBoard.MaxTasks; i += LinkInput.MaxBatch)
        {
            var lines = Enumerable.Range(i, Math.Min(LinkInput.MaxBatch, TaskBoard.MaxTasks - i))
                .Select(n => "https://demo.test/stream/" + n);
            Assert.True(board.Add(string.Join('\n', lines)) == null, "add preview tasks");
        }
        await board.WaitForIdleAsync();
        await Settle();
        Click(Find<Button>(Find<TaskView>(window, "TaskPage"), "BatchButton"));
        var panel = Find<BatchFilterPanel>(window, "FilterPanel");
        var filter = (BatchFilter)panel.DataContext;
        filter.Height = filter.Heights.Single(h => h.Value == 720);
        await Settle();
        var results = Find<ItemsControl>(panel, "Results");
        var generator = results.ItemContainerGenerator;
        int count = Enumerable.Range(0, board.AllCount).Count(i => generator.ContainerFromIndex(i) != null);
        Assert.True(count > 0 && count < board.AllCount && filter.MatchedCount == TaskBoard.MaxTasks,
            "measure only visible and cached results");
        var scroll = (ScrollViewer)VisualTreeHelper.GetChild(results, 0);
        scroll.ScrollToEnd();
        await Settle();
        await Settle();
        Assert.True(generator.ContainerFromIndex(board.AllCount - 1) is FrameworkElement { IsVisible: true },
            "last result can be reached");
        Click(Find<Button>(window, "ConfirmButton"));
        Assert.True(board.Cards.All(c => c.Selected?.Height == 720), "apply includes offscreen matches");
        window.Close();
        await Until(() => !window.IsVisible, "close large preview");
        Assert.Passed("200 pending tasks, virtualized preview, last row and offscreen selections");
    }
}
