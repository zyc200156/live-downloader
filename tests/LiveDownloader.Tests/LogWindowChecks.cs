using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Logging;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static class LogWindowChecks
{
    public static async Task RunAsync(string root, string? snapshots)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "日志测试")).FullName;
        var store = new PreferenceStore(Path.Combine(folder, "prefs.json"));
        var window = CreateWindow(store, new FakeProbe((_, _) => Task.FromResult(StreamInfo.Failed)));
        window.Board.Add("https://example.test/live?token=private-test\nbad");
        await window.Board.WaitForIdleAsync();
        var channel = window.Session.ForTask(1);
        channel.Command(Tool.YtDlp, ["--dump-single-json", "--skip-download", "--batch-file", "-"]);
        channel.Output(Tool.YtDlp, """{"live_status":"is_live","title":"private-test","height":1080,"fps":59.94}""");
        channel.Parsed(ProbeState.Live, 3);
        for (int i = 0; i < 550; i++) channel.Output(Tool.FFmpeg, $"frame={i}");
        channel.Progress(TimeSpan.FromSeconds(10), 7072674);
        channel.Write(LogLevel.WARN, "网络中断，1 秒后重试 1/3");
        channel.Write(LogLevel.OK, "重试成功，继续录制");
        Find<RadioButton>(window, "ShowLogs").IsChecked = true;
        var view = Find<LogView>(window, "LogPage");
        var search = Find<TextBox>(view, "Search");
        var level = Find<ComboBox>(view, "LevelBox");
        var export = Find<Button>(view, "ExportButton");
        var preview = Find<Button>(view, "PreviewButton");
        var raw = Find<TextBox>(window, "RawText");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        await Settle();
        Assert.True(window.Logs.Rows.Count >= 8 && view.IsVisible && export.IsEnabled, "running log page");
        Capture(window, snapshots, "logs");
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Capture(window, snapshots, "logs-small");
        search.Text = "无此日志";
        await Until(() => window.Logs.Empty, "search updates");
        Assert.True(!export.IsEnabled && preview.IsEnabled, "empty filter disables ordinary export only");
        Capture(window, snapshots, "logs-empty");

        int pickers = 0;
        window.LogFilePicker = (_, _) => { pickers++; return null; };
        Click(preview);
        await Settle();
        Assert.True(raw.IsReadOnly && raw.Text.Contains("yt-dlp:stdout") && raw.Text.Contains("frame=1"),
            "unfiltered session preview");
        Capture(window, snapshots, "raw-small");
        var next = Find<Button>(window, "NextPage");
        Click(next);
        Click(next);
        Assert.True(!next.IsEnabled && raw.Text.Contains("frame=549"), "last page is visible");
        Click(cancel);
        Assert.True(pickers == 0 && !Directory.GetFiles(folder).Any(), "cancel preview never invokes save dialog");
        Click(preview);
        Click(confirm);
        Assert.True(pickers == 1 && raw.IsVisible && !Directory.GetFiles(folder).Any(), "cancel picker preserves preview");
        Click(cancel);

        string file = Path.Combine(folder, "filtered.log");
        string full = Path.Combine(folder, "raw.log");
        window.LogFilePicker = (_, all) => all ? full : file;
        search.Text = "#01";
        level.SelectedIndex = window.Logs.Levels.ToList().IndexOf("CMD");
        await Until(() => window.Logs.Rows.Count == 1, "level and task match");
        Click(export);
        await Until(() => !window.Logs.Exporting, "export filtered");
        Assert.True(File.ReadAllLines(file).SequenceEqual(window.Logs.Filtered()), "exact filtered export");
        window.Width = 1444;
        window.Height = 852;
        await Settle();
        Click(preview);
        await Settle();
        Capture(window, snapshots, "raw-175", 1.75);
        var expected = window.Session.Snapshot().Lines.ToArray();
        channel.Output(Tool.FFmpeg, "frame=800");
        Click(confirm);
        await Until(() => !window.Logs.Exporting, "export snapshot");
        Assert.True(File.ReadAllLines(full).SequenceEqual(expected), "exported preview frozen at open time");
        LogChecks.AssertPrivate(File.ReadAllText(full));
        Assert.True(search.ContextMenu?.Items.Count == 3 && raw.ContextMenu?.Items.Count == 3, "local editing menus");
        Assert.Passed("WPF levels, filter, raw paging, both cancellations and exact frozen exports");

        Find<RadioButton>(window, "ShowSettings").IsChecked = true;
        var settings = Find<SettingsView>(window, "SettingsPage");
        var toggle = Find<CheckBox>(settings, "RetrySwitch");
        await Settle();
        Assert.True(toggle.IsChecked == true, "retry defaults on");
        toggle.IsChecked = false;
        await Settle();
        Assert.True(window.Settings.HasChanges && window.Settings.RetryOnDisconnect, "unsaved retry toggle");
        Click(Find<Button>(settings, "SaveButton"));
        Assert.True(!window.Settings.RetryOnDisconnect && !store.Load(out _).RetryOnDisconnect, "retry save");
        window.Close();
        await Until(() => !window.IsVisible, "close log window");
        Assert.Passed("WPF retry setting, old preferences and save boundary");
    }
}
