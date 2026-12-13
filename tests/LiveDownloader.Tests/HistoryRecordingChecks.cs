using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static class HistoryRecordingChecks
{
    // Use the real recorder and two isolated signals. A task may finish while the user
    // reads the confirmation, even when every initially visible row was selected.
    public static async Task RunAsync(string root, string tools, string parser)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "录制期间清除历史")).FullName;
        var settings = new PreferenceStore(Path.Combine(folder, "profile", "prefs.json"));
        Assert.True(settings.TrySave(new(folder, 0), out _), "history recording settings");
        var probe = new YtDlpProbe(parser);
        var recorder = new Recorder(probe, tools);
        var window = CreateWindow(settings, probe, recorder);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        var library = new TestSignalLibrary(Path.Combine(tools, "test-signal.zip"));
        var account = window.Accounts.CreateSample(DateTimeOffset.UtcNow.AddMinutes(10), true);
        await using var signed = new TestSignal(library, false, account);
        await using var demo = new TestSignal(library, true, douyinDemo: true);
        var board = window.Board;
        Assert.True(board.Add(signed.Link, account) == null && board.Add(demo.Link) == null, "local jobs");
        await board.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var center = window.Recordings;
        await center.Loaded;
        var cards = board.Cards;
        foreach (var card in cards)
        {
            card.TestKey = card.Input!.Key;
            Assert.True(card.CanRecord, card.Message);
        }
        Assert.True(cards[0].Input!.Account == account && cards[1].Input!.Account == null &&
            cards[1].Formats.Count == 2, "distinct test account and public demo");
        RecordingRequest Request(TaskCard card, int seconds) =>
            new(card.Input!, card.RecordingTitle, card.Selected!, folder, RecordingContainer.Mkv,
                StartPoint.Current, TimeSpan.FromSeconds(seconds));
        Assert.True(center.Start(cards[1], Request(cards[1], 3)), "first demo recording");
        await center.Completion.WaitAsync(TimeSpan.FromSeconds(45));
        var first = center.Entries.Single();
        Assert.True(first.Result.Playable, first.Result.Message);
        var history = Find<HistoryView>(window, "HistoryPage");
        Find<RadioButton>(window, "ShowHistory").IsChecked = true;
        await Settle();
        var checkbox = CardPart<CheckBox>(history, first, "HistoryCheck");
        var toggle = (IToggleProvider)new CheckBoxAutomationPeer(checkbox).GetPattern(PatternInterface.Toggle)!;
        toggle.Toggle();
        await Settle();
        Assert.True(Find<ListBox>(history, "HistoryList").SelectedItems.Count == 1, "toggle selected history");
        Assert.True(center.Start(cards[0], Request(cards[0], 7)) && center.Start(cards[1], Request(cards[1], 5)) &&
            center.Count == 2, "start both recordings");
        await Until(() => Directory.EnumerateFiles(settings.HistoryDirectory, "*.pending").Any(),
            "active checkpoint", 45);
        Click(Find<Button>(history, "ClearSelected"));
        await Settle();
        var review = Find<ListBox>(window, "ClearHistoryItems");
        Assert.True(review.IsVisible && review.Items.Count == 1 && ReferenceEquals(review.Items[0], first) &&
            center.Busy, "review the old row while still recording");
        await center.Completion.WaitAsync(TimeSpan.FromSeconds(60));
        var recordings = center.Entries.Select(e => e.Result).ToArray();
        Assert.True(review.IsVisible && review.Items.Count == 1 && recordings.Length == 3 &&
            recordings.All(item => item.Playable && File.Exists(item.FilePath)), "new jobs excluded from review");
        Click(Find<Button>(window, "ConfirmButton"));
        await center.Completion;
        Assert.True(center.Entries.Count == 2 && !center.Entries.Contains(first) && account.Available &&
            signed.DeniedRequests == 0 && !Directory.EnumerateFiles(settings.HistoryDirectory, "*.pending").Any(),
            "only the selected history is gone");
        window.Close();
        await Until(() => !window.IsVisible, "close after clearing history");

        var reopened = CreateWindow(settings, probe, recorder);
        await reopened.Recordings.Loaded;
        Assert.True(reopened.Recordings.Entries.Select(e => e.Result.Id).ToHashSet()
            .SetEquals(recordings.Where(x => x.Id != first.Result.Id).Select(x => x.Id)) &&
            reopened.Accounts.Items.Single().Available, "new rows and remembered test account survive restart");
        reopened.Accounts.Remove(reopened.Accounts.Items.Single());
        reopened.Close();
        await Until(() => !reopened.IsVisible, "close mixed recording window");
        await using var verifier = new RecordingOrigin(folder, tools);
        foreach (var recording in recordings) await verifier.DecodeAsync(recording.FilePath!);
        Assert.Passed("WPF clear review across two live jobs, account retention, restart and all three files decoded");
    }
}
