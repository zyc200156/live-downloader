using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static class RecordingWindowChecks
{
    public static async Task RunAsync(string root, string tools, string? snapshots)
    {
        await using var origin = new RecordingOrigin(root, tools);
        await origin.PrepareAsync();
        var probe = new FakeProbe((_, _) => Task.FromResult(origin.Info() with
            { Title = "测试直播 · 彩色画面与正弦音", Channel = "本地信号" }));
        var service = new Recorder(probe, tools);
        var store = new PreferenceStore(Path.Combine(root, "profile", "preferences.json"));
        var first = Directory.CreateDirectory(Path.Combine(root, "录制目录 A")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(root, "录制目录 B")).FullName;
        Assert.True(store.TrySave(new(first, 0, RecordingLimit: 1), out _), "save test folder");
        var window = CreateWindow(store, probe, service);
        await window.Recordings.Loaded;
        var tasks = Find<TaskView>(window, "TaskPage");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var settings = Find<SettingsView>(window, "SettingsPage");
        var overlay = Find<Grid>(window, "Overlay");

        Find<RadioButton>(window, "ShowSettings").IsChecked = true;
        Find<ComboBox>(settings, "ContainerBox").SelectedIndex = 1;
        await Settle();
        Click(Find<Button>(settings, "SaveButton"));
        Assert.Equal(RecordingContainer.Mp4, store.Load(out _).DefaultContainer, "default format");
        Find<RadioButton>(window, "ShowTasks").IsChecked = true;
        window.Board.Add(origin.Input.Address.OriginalString);
        await window.Board.WaitForIdleAsync();
        await Settle();
        var card = window.Board.Cards.Single();

        async Task OptionsAsync()
        {
            await Settle();
            Click(ActionButton(tasks, card, "RecordButton"));
            await RequireStartAsync(panel, confirm, "recording options");
            await Settle();
        }

        origin.KeepLive = true;
        await OptionsAsync();
        Assert.True(Find<RadioButton>(panel, "Mkv").IsChecked == true &&
            !Find<RadioButton>(panel, "Mp4").IsEnabled, "incompatible MP4 falls back");
        Assert.True(Find<RadioButton>(panel, "Beginning").IsEnabled, "rewind option");
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Find<RadioButton>(panel, "Timed").IsChecked = true;
        Find<TextBox>(panel, "Minutes").Text = "0";
        Click(confirm);
        Assert.True(overlay.IsVisible && !window.Recordings.Busy && Find<TextBlock>(window, "Validation").IsVisible,
            "zero duration stays in dialog");
        Find<TextBox>(panel, "Seconds").Text = "60";
        Click(confirm);
        Assert.True(!window.Recordings.Busy, "reject seconds above 59");
        Click(cancel);
        await OptionsAsync();
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Find<RadioButton>(panel, "Timed").IsChecked = true;
        await Settle();
        Capture(window, snapshots, "record-options");
        window.Width = 840;
        window.Height = 520;
        await Settle();
        var body = Find<ScrollViewer>(window, "DialogBody");
        Assert.True(body.ScrollableHeight > 0 && confirm.TransformToAncestor(window).Transform(new Point()).Y +
            confirm.ActualHeight <= window.ActualHeight, "compact dialog retains accessible footer");
        Capture(window, snapshots, "options-min");
        window.Width = 1160;
        window.Height = 750;
        Find<RadioButton>(panel, "UntilEnd").IsChecked = true;
        await Settle();
        Click(confirm);
        await Until(() => origin.Requests.Count >= 6, "recording media delivered");
        await Task.Delay(350);
        Assert.True(card.IsRecording && !card.CanRetry && card.Destination == first, "active card is locked");
        window.Board.Edit(card, "https://example.test/different");
        window.Board.Remove(card);
        window.Board.Add(origin.Input.Address.OriginalString + "-other");
        await window.Board.WaitForIdleAsync();
        Assert.True(window.Board.AllCount == 2 && card.IsRecording && window.Board.ReadyCount == 1 &&
            window.Board.RecordingCount == 1,
            "active card immutable while new link is parsed");
        Click(Find<Button>(window, "TemporaryButton"));
        Find<TextBox>(window, "TemporaryPath").Text = second;
        Click(confirm);
        Assert.True(card.Destination == first && window.Settings.EffectiveDirectory == second, "session override isolated");
        await Settle();
        Click(ActionButton(tasks, window.Board.Cards[1], "RecordButton"));
        Assert.True(window.Recordings.Stoppable.SequenceEqual([card]) && !overlay.IsVisible, "second recording refused");
        Click(ActionButton(tasks, card, "StopButton"));
        await Settle();
        Capture(window, snapshots, "stop");
        Click(cancel);
        Assert.True(card.IsRecording && card.CanStop, "cancel stop leaves live job active");
        await Settle();
        Capture(window, snapshots, "recording");
        Click(ActionButton(tasks, card, "StopButton"));
        Click(confirm);
        await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        var stopped = window.Recordings.Entries.Single().Result;
        Assert.True(stopped.Outcome == RecordingOutcome.Stopped && stopped.Playable &&
            Path.GetDirectoryName(stopped.FilePath) == first, "stopped file in original folder: " + stopped.Message);

        origin.KeepLive = false;
        origin.IsEvent = false;
        origin.Fragmented = true;
        origin.Requests.Clear();
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        await OptionsAsync();
        Assert.True(Find<RadioButton>(panel, "Mp4").IsChecked == true &&
            !Find<RadioButton>(panel, "Beginning").IsEnabled, "preferred MP4 and disabled rewind");
        Find<RadioButton>(panel, "Timed").IsChecked = true;
        Find<TextBox>(panel, "Minutes").Text = "0";
        Find<TextBox>(panel, "Seconds").Text = "2";
        Click(confirm);
        await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        var completed = window.Recordings.Entries.First().Result;
        Assert.True(completed.Outcome == RecordingOutcome.Completed && completed.FilePath!.EndsWith(".mp4") &&
            Path.GetDirectoryName(completed.FilePath) == second, "next recording uses session folder: " + completed.Message);
        await origin.DecodeAsync(completed.FilePath!);

        origin.Fragmented = false;
        origin.IsEvent = true;
        origin.FailMidstream = true;
        origin.Requests.Clear();
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        await OptionsAsync();
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Click(confirm);
        await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(window.Recordings.Entries.First().Incomplete, "partial recorded in history");
        Find<RadioButton>(window, "ShowHistory").IsChecked = true;
        await Settle();
        Capture(window, snapshots, "history");
        Find<RadioButton>(window, "ShowTasks").IsChecked = true;
        origin.Requests.Clear();
        origin.FailMidstream = false;
        origin.KeepLive = true;
        await OptionsAsync();
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Click(confirm);
        await Until(() => origin.Requests.Count >= 6, "exit test in progress");
        await Task.Delay(300);
        window.Close();
        Assert.True(window.IsVisible && overlay.IsVisible, "confirm close before exit");
        Click(cancel);
        Assert.True(window.IsVisible && card.CanStop, "cancel exit preserves recording");
        window.Close();
        Click(confirm);
        await Until(() => !window.IsVisible, "wait for clean exit");
        var reopened = CreateWindow(store, probe, service);
        await reopened.Recordings.Loaded;
        Assert.True(reopened.Board.AllCount == 0 && !reopened.Settings.HasTemporary &&
            reopened.Recordings.Entries.Count == 4 && reopened.Recordings.Entries.First().Stopped,
            "restart retains only defaults and recording history");
        foreach (string file in Directory.GetFiles(store.HistoryDirectory))
        {
            string json = File.ReadAllText(file);
            Assert.True(!json.Contains("private-test") && !json.Contains(".m3u8") && !json.Contains("http://"),
                "no stream links in saved history");
        }
        reopened.Close();
        await Settle();
        Assert.Passed("WPF recording, timing, stop/exit confirmation, locked paths, single slot and history after restart");
    }

    internal static Button ActionButton(DependencyObject parent, object card, string name) =>
        CardPart<Button>(parent, card, name);

    internal static void CheckSpacing(DependencyObject tasks, object card, string name)
    {
        var frame = CardPart<Border>(tasks, card, "CardFrame");
        var bar = CardPart<ProgressBar>(frame, card, name);
        var grid = (Grid)frame.Child;
        double top = bar.TransformToAncestor(frame).Transform(new Point()).Y;
        double bottom = frame.ActualHeight - top - bar.ActualHeight;
        double gap = bar.TransformToAncestor(grid).Transform(new Point()).Y - grid.RowDefinitions[0].ActualHeight;
        Assert.True(bar.IsVisible && bar.ActualWidth > 100 && bottom is >= 15 and <= 19 && gap is >= 10 and <= 14,
            $"{name} missing or overlaps content, gap {gap:F1}, bottom {bottom:F1}");
    }

    internal static T CardPart<T>(DependencyObject parent, object card, string name) where T : FrameworkElement
    {
        static IEnumerable<T> Parts(DependencyObject view)
        {
            if (view is T part) yield return part;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(view); i++)
                foreach (var child in Parts(VisualTreeHelper.GetChild(view, i))) yield return child;
        }
        return Parts(parent).Single(b => b.DataContext == card && b.Name == name);
    }

    // A finished but rejected review leaves the button disabled. Don't spend the rest of a
    // finite test stream waiting for it to become enabled or lose the actual reason for failure.
    internal static async Task RequireStartAsync(RecordingPanel panel, Button confirm, string operation,
        double timeoutSeconds = 22.5)
    {
        // The ScrollViewer can defer the child panel's first layout until after a fast reply.
        await Until(() => panel.Visibility != Visibility.Visible || !Equals(confirm.Content, "正在复核…"),
            operation, timeoutSeconds);
        await Settle();
        Assert.True(panel.IsVisible && confirm.IsVisible, operation + ": recording options not shown");
        if (confirm.IsEnabled) return;

        // Only the UI explanations for synthetic sources, never task inputs or tool stderr.
        var failed = Find<ItemsControl>(panel, "BatchItems").Items.OfType<RecordingCandidate>()
            .Where(c => c.Failed).Select(c => $"#{c.Card.Number} {c.Options!.Explanation}").ToArray();
        string reason = failed.Length == 0 ? Find<TextBlock>(panel, "Explanation").Text : string.Join(" / ", failed);
        throw new InvalidOperationException($"{operation}: {reason}");
    }

    internal static async Task Until(Func<bool> predicate, string operation, double timeoutSeconds = 22.5)
    {
        // Retain the existing polling budget unless waiting for a real subprocess or for shutdown.
        const int intervalMs = 50;
        int attempts = (int)Math.Ceiling(timeoutSeconds * 1000 / intervalMs);
        for (int i = 0; i < attempts; i++)
        {
            if (predicate()) return;
            await Task.Delay(intervalMs);
        }
        throw new TimeoutException(operation);
    }
}
