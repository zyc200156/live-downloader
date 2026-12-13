using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static class MultiSignalChecks
{
    public static async Task RunAsync(string root, string tools, string parser, string? snapshots)
    {
        var profile = new PreferenceStore(Path.Combine(root, "parallel", "preferences.json"));
        var first = Directory.CreateDirectory(Path.Combine(root, "并行目录 A")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(root, "并行目录 B")).FullName;
        Assert.True(profile.TrySave(new(first, 0, RecordingLimit: 2), out _), "test profile");
        var probe = new YtDlpProbe(parser);
        var window = CreateWindow(profile, probe, new Recorder(probe, tools));
        RecordingResult[] results;
        try
        {
            results = await ExerciseAsync(window, first, second, root, tools, snapshots);
        }
        catch (Exception error)
        {
            // Report the original failure even if later teardown also fails. Never print task URLs.
            Console.Error.WriteLine(error);
            foreach (var card in window.Board.Cards)
                Console.Error.WriteLine($"Channel {card.Number}: {card.Status} {card.ProgressLabel}");
            foreach (var entry in window.Recordings.Entries)
                Console.Error.WriteLine($"Result: {entry.Result.Outcome} {entry.Result.Message}");
            throw;
        }
        finally
        {
            // A failed check may leave a recorder holding its .pending journal. Drain all jobs
            // before the test folder is disposed, including when an assertion or a wait fails.
            window.Recordings.Stop(window.Recordings.Stoppable);
            window.Close();
            await Until(() => !window.IsVisible, "release synthetic sources", timeoutSeconds: 60);
            await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(60));
        }

        var restored = new HistoryStore(profile.HistoryDirectory).Load();
        Assert.True(!restored.Incomplete && restored.Entries.Select(r => r.Id).Order().SequenceEqual(
            results.Select(r => r.Id).Order()), "all three history items persisted");
        Assert.Passed("three real concurrent recordings, slot changes, per-job paths, single/all stops, decode and handle release");
    }

    private static async Task<RecordingResult[]> ExerciseAsync(MainWindow window, string first, string second,
        string root, string tools, string? snapshots)
    {
        var view = Find<TaskView>(window, "TaskPage");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var overlay = Find<Grid>(window, "Overlay");
        var board = window.Board;
        var center = window.Recordings;
        var cards = board.Cards;
        await Settle();
        Click(Find<Button>(view, "AddButton"));
        await Settle();
        Capture(window, snapshots, "add-signals");
        Click(Find<Button>(window, "GroupSignalButton"));
        await Until(() => cards.Count == 3, "add three signals");
        await board.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        await Settle();
        Assert.True(board.ReadyCount == 3 && cards.Select(c => c.TestKey).Distinct().Count() == 3,
            "three distinct local channels: " + string.Join(" / ", cards.Select(c => c.Message)));
        Assert.True(cards.Select(c => c.Formats.Count).SequenceEqual([2, 2, 1]), "two dual, one single rendition");
        Assert.True(cards.All(c => c.Formats.Any(f => f is { Height: 180, Fps: 25 })), "mandatory rendition");
        foreach (var card in cards) card.Selected = card.Formats.Single(f => f.Height == 180);
        async Task<BatchFilter> PreviewAsync()
        {
            Click(Find<Button>(view, "BatchButton"));
            var filter = Find<BatchFilterPanel>(window, "FilterPanel");
            var model = (BatchFilter)filter.DataContext;
            Find<ComboBox>(filter, "HeightBox").SelectedItem = model.Heights.Single(c => c.Value == 360);
            Find<ComboBox>(filter, "RateBox").SelectedItem = model.Rates.Single(c => c.Value == 30);
            await Settle();
            return model;
        }

        var preview = await PreviewAsync();
        Assert.Equal(2, preview.MatchedCount, "360p30 preview");
        Capture(window, snapshots, "batch-preview");
        Click(cancel);
        Assert.True(cards.All(c => c.Selected?.Height == 180 && !c.HasBatchNote), "cancel does not apply");
        await PreviewAsync();
        Click(confirm);
        await Settle();
        Assert.True(cards.Take(2).All(c => c.Selected is { Height: 360, Fps: 30 }) &&
            cards[2].Selected?.Height == 180 && cards[2].HasBatchNote, "matched and retained choices");
        Capture(window, snapshots, "batch-applied");
        Assert.Passed("WPF three local HLS channels with real yt-dlp, two exact matches and one retained quality");

        Click(Find<Button>(view, "StartAllButton"));
        // The real parser itself has a 45-second timeout on the hosted Windows desktop.
        await RequireStartAsync(panel, confirm, "2 parallel preflights", timeoutSeconds: 60);
        Assert.Equal("开始 2 路", confirm.Content, "limit");
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        await Settle();
        Capture(window, snapshots, "batch-start");
        Click(confirm);
        Assert.True(center.Count == 2 && cards[2].CanRecord, "overflow is pending");
        await Settle();
        Click(ActionButton(view, cards[2], "RecordButton"));
        Assert.True(!overlay.IsVisible && cards[2].CanRecord, "single launch also respects the limit");
        Click(Find<Button>(window, "TemporaryButton"));
        Find<TextBox>(window, "TemporaryPath").Text = second;
        Click(confirm);
        Find<RadioButton>(window, "ShowSettings").IsChecked = true;
        var settings = Find<SettingsView>(window, "SettingsPage");
        Find<ComboBox>(settings, "LimitBox").SelectedItem = 3;
        await Settle();
        Click(Find<Button>(settings, "SaveButton"));
        Find<RadioButton>(window, "ShowTasks").IsChecked = true;
        await Settle();
        Assert.True(cards[2].CanRecord && center.Available == 1, "raising the limit does not auto-start");
        Click(ActionButton(view, cards[2], "RecordButton"));
        await RequireStartAsync(panel, confirm, "remaining channel review", timeoutSeconds: 60);
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Click(confirm);
        await Until(() => center.Count != 3 || cards.All(c => c.CanSimulate),
            "real media on three independent FFmpeg processes", timeoutSeconds: 60);
        Assert.True(cards.All(c => c.CanSimulate && c.Status == "录制中"),
            "three active channels with at least two seconds of written media");
        Assert.True(center.Count == 3 && board.RecordingCount == 3 && board.ReadyCount == 0 &&
            cards.Take(2).All(c => c.Destination == first) && cards[2].Destination == second, "locked paths");
        await Settle();
        Capture(window, snapshots, "parallel");
        window.Width = 1445;
        window.Height = 855;
        await Settle();
        Capture(window, snapshots, "parallel-175", 1.75);
        window.Width = 1160;
        window.Height = 750;
        await Settle();
        Click(Find<Button>(view, "StopAllButton"));
        var list = Find<ItemsControl>(window, "StopItems");
        Assert.True(list.Items.Cast<TaskCard>().SequenceEqual(cards), "all three jobs in confirmation");
        await Settle();
        Capture(window, snapshots, "cancel-all");
        Click(cancel);
        Assert.True(cards.All(c => c.CanStop), "dismiss preserves all recordings");
        await Until(() => cards[1].CanSimulate, "second test feed is writable");
        await Settle();
        Click(ActionButton(view, cards[1], "SimulateButton"));
        Find<ComboBox>(window, "DropDuration").SelectedIndex = 1;
        await Settle();
        Click(confirm);
        await Until(() => cards[1].IsRetrying || center.Count != 3, "second stream is reconnecting");
        Assert.True(cards[1].IsRetrying && center.Count == 3, "retry holds all recording slots");
        var previous = cards[0].ProgressLabel;
        await Until(() => cards[0].ProgressLabel != previous, "first stream continues to receive media");
        Assert.True(cards[1].CanStop && cards[1].IsRetrying && !cards[0].IsRetrying && !cards[2].IsRetrying,
            "only interrupted task retries");
        await Settle();
        Capture(window, snapshots, "concurrent-retry");
        Click(ActionButton(view, cards[1], "StopButton"));
        Assert.True(list.Items.Count == 1 && list.Items[0] == cards[1], "single stop scope");
        Click(confirm);
        await Until(() => center.Count == 2, "second channel finalized");
        Assert.True(cards[0].CanStop && cards[2].CanStop && cards[1].CanRecord && center.Entries.Single().Stopped,
            "stop one leaves two running and one pending");
        Assert.Passed("three real streams, stop one during backoff while other lanes advance");
        Click(Find<Button>(view, "StopAllButton"));
        Assert.True(list.Items.Cast<TaskCard>().SequenceEqual([cards[0], cards[2]]), "exclude pending");
        Click(confirm);
        await center.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(!center.Busy && board.ReadyCount == 3 && center.Entries.Count == 3, "no extra starts");
        await using var verifier = new RecordingOrigin(root, tools);
        var results = center.Entries.Select(e => e.Result).ToArray();
        Assert.True(results.Select(r => r.FilePath).Distinct().Count() == 3 &&
            results.Count(r => Path.GetDirectoryName(r.FilePath) == first) == 2 &&
            results.Single(r => Path.GetDirectoryName(r.FilePath) == second).Quality.Contains("180p"), "isolated output");
        foreach (var result in results)
        {
            Assert.True(result.Outcome == RecordingOutcome.Stopped && result.Playable && result.Bytes > 1000,
                "stopped cleanly: " + result.Message);
            await verifier.DecodeAsync(result.FilePath!);
            using var exclusive = File.Open(result.FilePath!, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        Assert.True(!Directory.EnumerateFiles(first, "*.part.*").Any() && !Directory.EnumerateFiles(second, "*.part.*").Any(),
            "no temporary files remain after successful finalization");
        return results;
    }
}
