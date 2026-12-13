using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Douyin;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static partial class DouyinChecks
{
    private static async Task WindowAsync(string root, string? snapshots)
    {
        int requests = 0;
        object reply = Maps("720x1280");
        string session = "456";
        bool fresh = false;
        using var http = new HttpClient(new Handler((message, _) =>
        {
            requests++;
            string html = Page(session: session, streams: reply);
            return Task.FromResult(PageReply(fresh ? html.Replace("local-only", "renewed") : html));
        }));
        var probe = new YtDlpProbe("unused.exe") { Rooms = new DouyinProbe(http) };
        var window = CreateWindow(new PreferenceStore(Path.Combine(root, "抖音窗口", "prefs.json")), probe);
        var page = Find<TaskView>(window, "TaskPage");
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Click(Find<Button>(page, "AddButton"));
        await Settle();
        Assert.True(Find<ScrollViewer>(window, "DialogBody").ScrollableHeight == 0 &&
            Find<Button>(window, "DouyinDemoButton").IsVisible, "demo visible at minimum size");
        Capture(window, snapshots, "douyin-add");
        var editor = Find<TextBox>(window, "LinkBox");
        editor.Text = Room + "?track=discard";
        Click(Find<Button>(window, "QuickImport"));
        Assert.True(Find<RadioButton>(window, "FileMode").IsChecked == true, "appropriate authorization method");
        window.ReadAuthorizationText = () => AccountText;
        Click(Find<Button>(window, "PasteAccountButton"));
        Assert.True(Find<TextBlock>(window, "AccountFileHint").Text.Contains("抖音"), "detected site");
        Click(Find<Button>(window, "CancelButton"));
        editor.Text += "\n" + Room + "\nhttps://www.douyin.com/video/12";
        Click(Find<Button>(window, "ConfirmButton"));
        await window.Board.WaitForIdleAsync();
        var cards = window.Board.Cards;
        Assert.True(requests == 1 && cards.Count == 3 && cards[0].CanRecord &&
            cards[0].Selected?.Label.Contains("720 × 1280") == true && cards[1].State == ProbeState.Duplicate &&
            cards[2].State == ProbeState.NotLive, "desktop room, tracking deduplication and short video");
        window.Width = 1160;
        window.Height = 750;
        await Settle();
        Capture(window, snapshots, "douyin-cards");
        reply = new { hls_pull_url = "https://unsupported.example.test/live/not-published" };
        var card = cards[0];
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        await Settle();
        Assert.True(!card.CanRecord && card.State == ProbeState.NoFormats &&
            card.Message.Contains("DY-02") && !card.Message.Contains("not-published"), "actionable and private format error");
        Capture(window, snapshots, "douyin-node-error");
        reply = BitrateMap();
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        await Settle();
        var picker = CardPart<ComboBox>(page, card, "FormatPicker");
        Assert.True(picker.IsVisible && picker.Items.Count == 8, "both protocols at four tiers in WPF");
        picker.SelectedItem = card.Formats.Single(f => f.Container == "FLV" && f.Bitrate == 3000);
        await Settle();
        Assert.True(card.Selected is { Container: "FLV", Bitrate: 3000 } && card.FormatDetail.Contains("3000 kbps") &&
            card.CanRecord, "selected bitrate passed through the WPF binding");
        Capture(window, snapshots, "douyin-bitrates");
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Capture(window, snapshots, "douyin-bitrates-small");
        Assert.Passed("WPF Douyin private diagnosis, retry with eight choices, selected bitrate and protocol binding");

        var chosen = card.Selected!;
        fresh = true;
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        await Settle();
        Assert.True(card.CanRecord && card.Selected is { Container: "FLV", Bitrate: 3000 } current &&
            current.Sources!.Video.Address.Query.Contains("renewed") && chosen.Matches(current) &&
            !ReferenceEquals(chosen, current) && chosen.WithoutSources().Sources == null, "fresh transport, same selection");
        reply = new { hls_pull_url = "https://unsupported.example.test/fixture" };
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        Assert.True(!card.CanRecord && card.Selected == null && !card.HasFormats, "no stale address after failed refresh");
        reply = BitrateMap();
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        Assert.True(card.Selected != null && chosen.Matches(card.Selected), "recovery retains the selected format");
        session = "777";
        window.Board.Retry(card);
        await window.Board.WaitForIdleAsync();
        await Settle();
        Assert.True(card.Selected == null && !card.CanRecord && window.Board.Pending.Count == 0 &&
            !window.Board.HasReady && card.Message.Contains("重新选择") && picker.SelectedItem == null,
            "changed session does not silently join a batch");
        CaptureElement(CardPart<Border>(page, card, "CardFrame"), snapshots, "douyin-reselect", 1.5);
        picker.SelectedIndex = 1;
        await Settle();
        Assert.True(card.CanRecord && window.Board.ReadyCount == 1 && window.Board.Pending.Contains(card) &&
            !card.Message.Contains("重新选择"), "explicit choice admits the new broadcast");
        Assert.Passed("WPF Douyin original variant across fresh URL and temporary failure, reselect on new broadcast");
        window.Close();
        await Until(() => !window.IsVisible, "close Douyin cards window");
        Assert.Passed("WPF Douyin link editor, direct authorization route, deduplication, portrait variants and video feedback");
    }

    private static async Task DemoAsync(string root, string tools, string parser, string? snapshots)
    {
        using var http = new HttpClient(new Handler((_, _) => throw new InvalidOperationException("offline sample accessed room network")));
        var probe = new YtDlpProbe(parser) { Rooms = new DouyinProbe(http) };
        string folder = Directory.CreateDirectory(Path.Combine(root, "抖音样例")).FullName;
        var store = new PreferenceStore(Path.Combine(root, "样例配置", "prefs.json"));
        Assert.True(store.TrySave(new(folder, 0), out _), "demo output");
        var window = CreateWindow(store, probe, new LiveDownloader.Core.Recording.Recorder(probe, tools));
        var tasks = Find<TaskView>(window, "TaskPage");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        var confirm = Find<Button>(window, "ConfirmButton");
        await Settle();
        Click(Find<Button>(tasks, "AddButton"));
        await Settle();
        Click(Find<Button>(window, "DouyinDemoButton"));
        await Until(() => window.Board.AllCount == 1, "start demo signal");
        await window.Board.WaitForIdleAsync();
        var card = window.Board.Cards.Single();
        var input = card.Input!;
        Assert.True(input.Address.IsLoopback && card.CanRecord && card.Title.Contains("抖音离线样例") &&
            card.Formats.Count == 2 && card.Formats.All(f => f.Sources!.Video.Address.Authority == input.Address.Authority),
            "demo never returns a real CDN URL");
        await Settle();
        Capture(window, snapshots, "douyin-demo");
        Click(RecordingWindowChecks.ActionButton(tasks, card, "RecordButton"));
        await RequireStartAsync(panel, confirm, "demo preflight");
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Find<RadioButton>(panel, "Timed").IsChecked = true;
        Find<TextBox>(panel, "Minutes").Text = "0";
        Find<TextBox>(panel, "Seconds").Text = "3";
        Click(confirm);
        Assert.True(card.IsRecording, "demo started");
        await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(50));
        var result = window.Recordings.Entries.Single().Result;
        Assert.True(result.Playable && result.Duration.TotalSeconds is > 2.5 and < 3.5 &&
            result.Title.Contains("离线样例"), result.Message);
        window.Close();
        await Until(() => !window.IsVisible, "close demo");
        Assert.True(DouyinDemo.Inspect(input) == null, "demo removed on exit");
        Assert.Passed("WPF Douyin offline demo, local playlists, preflight, timed video, history and cleanup");
    }
}
