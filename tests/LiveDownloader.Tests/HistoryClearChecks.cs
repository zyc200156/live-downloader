using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static class HistoryClearChecks
{
    private static RecordingResult Sample(int minutes, string title) => new(Guid.NewGuid(),
        new DateTimeOffset(2026, 12, 12, 15, 30, 0, TimeSpan.Zero).ToLocalTime().AddMinutes(minutes),
        title, "1080p", $@"D:\自制样例\{title}.mkv", RecordingOutcome.Completed,
        TimeSpan.FromSeconds(72), 32600000, "已达到指定时长。");

    private static RecordingResult Interrupted(RecordingResult basis, string folder) => basis with
    {
        Outcome = RecordingOutcome.Interrupted,
        FilePath = Path.Combine(folder, $"Live-{basis.Id:N}.part.mkv"),
        Message = "录制已中断，可尝试恢复片段。"
    };

    public static async Task RunAsync(string root, string? snapshots)
    {
        StorageChecks(root);
        var preferences = new PreferenceStore(Path.Combine(root, "clear-history", "preferences.json"));
        var store = new HistoryStore(preferences.HistoryDirectory);
        var first = Sample(0, "海岸日落 · 延时摄影");
        var second = Interrupted(Sample(-12, "夜空观测 · 流星雨"), @"D:\自制样例");
        var third = Sample(-30, "手作课堂 · 蓝染") with { Outcome = RecordingOutcome.Stopped,
            Message = "已按要求停止，成片已检查并保存。", FilePath = @"D:\自制样例\手作课堂 · 蓝染.mp4" };
        Assert.True(store.TryAdd(first) && store.TryAdd(second) && store.TryAdd(third), "prepare sample history");
        var probe = new FakeProbe((_, _) => throw new InvalidOperationException());
        var window = CreateWindow(preferences, probe);
        window.Height = 538;
        var center = window.Recordings;
        await center.Loaded;
        Find<RadioButton>(window, "ShowHistory").IsChecked = true;
        await Settle();
        var view = Find<HistoryView>(window, "HistoryPage");
        var list = Find<ListBox>(view, "HistoryList");
        var batch = Find<Button>(view, "ClearSelected");
        var all = Find<Button>(view, "SelectAllHistory");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var review = Find<ListBox>(window, "ClearHistoryItems");
        var rows = center.Entries;
        Assert.True(rows.Count == 3 && !batch.IsEnabled && !center.ClearHistory([]) &&
            !center.ClearHistory([rows[0], rows[0]]) && !center.ClearHistory([new(first)]),
            "cannot remove empty, duplicate or replaced history rows");
        Click(all);
        Assert.True(list.SelectedItems.Count == 3 && Equals(all.Content, "取消全选"), "select all");
        Click(all);
        Assert.True(list.SelectedItems.Count == 0 && !batch.IsEnabled, "unselect all");
        CardPart<CheckBox>(view, rows[0], "HistoryCheck").IsChecked = true;
        CardPart<CheckBox>(view, rows[1], "HistoryCheck").IsChecked = true;
        await Settle();
        Assert.True(list.SelectedItems.Count == 2 && batch.IsEnabled &&
            Find<TextBlock>(view, "ClearLabel").Text.EndsWith("2"), "batch follows the checkboxes");
        CaptureElement(view, snapshots, "history-select", 1.25, window.Background);
        Click(batch);
        await Settle();
        Assert.True(review.Items.Count == 2 && Find<TextBlock>(window, "ClearHistoryHint").Text.Contains("1 条") &&
            Find<TextBlock>(window, "DialogTitle").Text.Contains("2 条"), "review includes recovery warning and exact count");
        CaptureElement(Find<Border>(window, "DialogFrame"), snapshots, "history-confirm", 1.5);
        Click(cancel);
        Assert.True(list.SelectedItems.Count == 2 && review.ItemsSource == null &&
            store.Load().Entries.SequenceEqual([first, second, third]), "cancel keeps selection and disk intact");

        Click(CardPart<Button>(view, rows[2], "ClearEntry"));
        await Settle();
        Assert.True(review.Items.Count == 1 && ReferenceEquals(review.Items[0], rows[2]) &&
            !Find<TextBlock>(window, "ClearHistoryHint").Text.Contains("片段"), "single clear ignores batch selection");
        Click(confirm);
        await center.Completion;
        await Settle();
        Assert.True(list.SelectedItems.Count == 2 && store.Load().Entries.SequenceEqual([first, second]),
            "single deletion persisted without disturbing checked rows");
        Assert.Passed("single history removal, batch selection, fragment warning and non-destructive cancellation");

        Click(batch);
        await Settle();
        var added = Sample(2, "确认期间刚完成的录制");
        Assert.True(store.TryAdd(added), "concurrent history");
        rows.Insert(0, new(added));
        using (File.Open(Path.Combine(preferences.HistoryDirectory, $"{second.Id:N}.json"),
            FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(2, review.Items.Count, "new rows stay outside the confirmation");
            Click(confirm);
            Assert.True(center.Clearing && !center.CanChangeHistory && !center.Recover(rows[2], root)
                && !center.ClearHistory([rows[0]]), "clearing excludes recovery or another clear");
            await center.Completion;
        }
        await Settle();
        Assert.True(rows.Count == 2 && rows[0].Result == added && rows[1].Result == second &&
            list.SelectedItems.Count == 1 && ReferenceEquals(list.SelectedItem, rows[1]) &&
            Find<TextBlock>(window, "ToastText").Text.Contains("1 条未清除") && center.CanChangeHistory,
            "keep locked and new entries, report partial failure");
        Click(batch);
        Click(confirm);
        await center.Completion;
        Assert.True(store.Load().Entries.SequenceEqual([added]), "retry only failed items");
        window.Close();
        await Settle();
        var reopened = CreateWindow(preferences, probe);
        await reopened.Recordings.Loaded;
        Assert.True(reopened.Recordings.Entries.Single().Result == added, "remain cleared across restart");
        Find<RadioButton>(reopened, "ShowHistory").IsChecked = true;
        reopened.Width = reopened.MinWidth;
        reopened.Height = reopened.MinHeight;
        await Settle();
        view = Find<HistoryView>(reopened, "HistoryPage");
        list = Find<ListBox>(view, "HistoryList");
        all = Find<Button>(view, "SelectAllHistory");
        for (int i = 0; i < 100; i++)
        {
            var entry = Sample(-60 - i, $"样例 {i:000}");
            Assert.True(store.TryAdd(entry), "prepare scrolling list");
            reopened.Recordings.Entries.Add(new(entry));
        }
        await Settle();
        Click(all);
        list.ScrollIntoView(list.Items[100]);
        await Settle();
        Assert.True(list.SelectedItems.Count == 101 &&
            CardPart<CheckBox>(view, list.Items[100], "HistoryCheck").IsChecked == true,
            "select all includes rows outside the viewport");
        CaptureElement(view, snapshots, "history-compact", 1.75, reopened.Background);
        Click(Find<Button>(view, "ClearSelected"));
        await Settle();
        Assert.Equal(101, Find<ListBox>(reopened, "ClearHistoryItems").Items.Count, "review all selected rows");
        Click(Find<Button>(reopened, "ConfirmButton"));
        await reopened.Recordings.Completion;
        await Settle();
        Assert.True(!all.IsVisible && list.Items.Count == 0 && store.Load().Entries.Count == 0,
            "empty history persisted and no batch buttons");
        reopened.Close();
        await Settle();
        Assert.Passed("history snapshot, locked row retry, restart and virtualized 101-row selection");
    }

    private static void StorageChecks(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "clear-store")).FullName;
        var store = new HistoryStore(folder);
        var active = Interrupted(Sample(0, "中断测试"), folder);
        var other = Path.Combine(folder, "other.txt");
        File.WriteAllText(other, "keep");
        File.WriteAllText(active.FilePath!, "fragment");
        using (var journal = new RecordingJournal(folder))
        {
            journal.Begin(active);
            Assert.True(!store.TryClear(active) && store.Load().Entries.Count == 0, "never touch active marker");
        }
        var stale = store.Load().Entries.Single();
        Assert.True(!store.TryClear(Interrupted(stale, root)) && store.TryClear(stale) && store.TryClear(stale) &&
            store.Load().Entries.Count == 0, "stale marker validated, removed once and not resurrected");
        var expected = Sample(-1, "未更新");
        string json = Path.Combine(folder, $"{expected.Id:N}.json");
        string temp = json + ".tmp";
        File.WriteAllText(temp, "other writer");
        Assert.True(store.TryAdd(expected) && !store.TryClear(expected with { Title = "已修改" }) &&
            store.Load().Entries.Single() == expected, "preserve changed record");
        File.SetAttributes(json, FileAttributes.ReadOnly);
        try { Assert.True(!store.TryClear(expected) && File.Exists(json), "read-only metadata retained"); }
        finally { File.SetAttributes(json, FileAttributes.Normal); }
        File.WriteAllText(json, "{");
        Assert.True(!store.TryClear(expected) && File.ReadAllText(json) == "{", "invalid record preserved");
        File.WriteAllBytes(json, new byte[65537]);
        Assert.True(!store.TryClear(expected) && new FileInfo(json).Length == 65537, "oversized record preserved");
        Assert.True(File.ReadAllText(active.FilePath!) == "fragment" && File.ReadAllText(other) == "keep" &&
            File.ReadAllText(temp) == "other writer", "never delete fragments, unrelated files or temporary files");
        Assert.Passed("history metadata validation, active journal, removed elsewhere and unrelated files");
    }
}
