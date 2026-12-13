using System.Windows.Controls;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static class OutageWindowChecks
{
    public static async Task RunAsync(string root, string tools, string parser, string? snapshots)
    {
        string input = Directory.CreateDirectory(Path.Combine(root, "断线测试 A")).FullName;
        string output = Directory.CreateDirectory(Path.Combine(root, "另存目标 B")).FullName;
        var store = new PreferenceStore(Path.Combine(root, "断线设置", "prefs.json"));
        Assert.True(store.TrySave(new(input, 0), out _), "save preferences");
        var probe = new YtDlpProbe(parser);
        var window = CreateWindow(store, probe, new Recorder(probe, tools));
        var view = Find<TaskView>(window, "TaskPage");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var center = window.Recordings;
        await Settle();

        Click(Find<Button>(view, "AddButton"));
        await Settle();
        Click(Find<Button>(window, "SignalButton"));
        await Until(() => window.Board.AllCount == 1, "add test stream");
        await window.Board.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(50));
        var card = window.Board.Cards.Single();
        await Settle();
        Click(ActionButton(view, card, "RecordButton"));
        await RequireStartAsync(panel, confirm, "preflight before outage");
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Click(confirm);
        await Until(() => card.CanSimulate, "on-air sample");
        Assert.True(!window.Session.Since(0).Any(x => x.Level == LiveDownloader.Core.Logging.LogLevel.ERROR),
            "successful launch does not report an error for informational stderr");
        var concurrent = new HistoryStore(store.HistoryDirectory).Load();
        Assert.True(!concurrent.Incomplete && concurrent.Entries.Count == 0, "active file not treated as interrupted");
        await Settle();
        Click(ActionButton(view, card, "SimulateButton"));
        await Settle();
        Capture(window, snapshots, "short-drop");
        Click(confirm);
        await Until(() => card.Status.StartsWith("重试"), "first retry is visible");
        Assert.True(card.CanStop && center.Count == 1, "backoff holds slot, still stoppable");
        Capture(window, snapshots, "reconnecting");
        await Until(() => card.CanSimulate && window.Session.Since(0).Any(x => x.Message.Contains("重试成功")),
            "recovered after two errors");
        await Settle();
        Click(ActionButton(view, card, "SimulateButton"));
        Find<ComboBox>(window, "DropDuration").SelectedIndex = 1;
        await Settle();
        Click(confirm);
        await center.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        var failed = center.Entries.Single();
        Assert.True(failed.CanRecover && failed.Result.Message.Contains("3 次") &&
            !Directory.EnumerateFiles(store.HistoryDirectory, "*.pending").Any(), "retry exhausted, marker retired");
        LogChecks.AssertPrivate(string.Join('\n', window.Session.Snapshot().Lines));
        Find<RadioButton>(window, "ShowLogs").IsChecked = true;
        await Settle();
        Capture(window, snapshots, "logs-real");
        string raw = string.Join('\n', window.Session.Snapshot().Lines);
        Assert.True(raw.Contains("[#01] [yt-dlp:stdout]") && raw.Contains("[#01] [ffmpeg:stdout]") &&
            raw.Contains("HTTP 503") && raw.Contains("重试 3/3"), "tools routed to the right task");
        window.Close();
        await Until(() => !window.IsVisible, "close before recovery");
        Assert.Passed("WPF synthetic short and prolonged interruption, retry counter, task-scoped logs and no live marker");

        var next = CreateWindow(store, probe, new Recorder(probe, tools));
        await next.Recordings.Loaded;
        Assert.True(next.Session.Snapshot().Count == 1, "a new launch starts a new log");
        Find<RadioButton>(next, "ShowHistory").IsChecked = true;
        var history = Find<HistoryView>(next, "HistoryPage");
        await Settle();
        var entry = next.Recordings.Entries.Single();
        var button = ActionButton(history, entry, "RecoverButton");
        Click(button);
        await Settle();
        Click(Find<Button>(next, "CancelButton"));
        await Settle();
        Assert.True(Directory.GetFiles(output).Length == 0 && !next.Recordings.Recovering, "cancel recovery preview");
        Click(button);
        Find<TextBox>(next, "RecoveryDirectory").Text = output;
        await Settle();
        Capture(next, snapshots, "recover-confirm");
        Click(Find<Button>(next, "ConfirmButton"));
        Assert.True(!next.Recordings.Recover(entry, output) && !next.Recordings.CanChangeHistory &&
            !next.Recordings.ClearHistory([entry]), "recovery excludes both clear and duplicate recovery");
        await next.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        var restored = next.Recordings.Entries.First().Result;
        Assert.True(restored is { Outcome: RecordingOutcome.Recovered, Playable: true } &&
            File.Exists(entry.Location) && Path.GetDirectoryName(restored.FilePath) == output, "recovered in new folder");
        await using var verifier = new RecordingOrigin(root, tools);
        await verifier.DecodeAsync(restored.FilePath!);
        await Settle();
        Capture(next, snapshots, "recovered");
        next.Close();
        await Until(() => !next.IsVisible, "close after recovery");
        Assert.Equal(2, new HistoryStore(store.HistoryDirectory).Load().Entries.Count, "both history items persisted");
        Assert.Passed("WPF restore after restart, original retained, new destination, verified history and media");
    }
}
