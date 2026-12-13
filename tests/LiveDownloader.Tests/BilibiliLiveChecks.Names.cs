using System.Net;
using System.Net.Http;
using System.Windows.Controls;
using System.Windows.Media;
using LiveDownloader.App.Controls;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static partial class BilibiliLiveChecks
{
    private static async Task NamingAsync(string root, string tools, StreamInfo info, HttpClient media,
        RecordingOrigin signal, string? snapshots)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "标题录像")).FullName;
        var settings = new PreferenceStore(Path.Combine(folder, "preferences.json"));
        Assert.True(settings.TrySave(new(folder, 0), out _), "save naming profile");
        var probe = new FakeProbe((input, _) => Task.FromResult(info with
        {
            Formats = info.Formats!.Select(f => f with { AudioCodec = "AAC" }).ToArray(),
            Preview = input.Address.AbsolutePath switch
            {
                "/12345" => new(Title, Author, [new Uri(Cover)]),
                "/23456" => new("云端 / 读书会：第二期?", null, []),
                _ => new(null, null, [])
            }
        }));
        var window = CreateWindow(settings, probe, new Recorder(probe, tools) { MediaClient = media });
        byte[] jpeg = Poster();
        using var pictures = new HttpClient(new Handler((_, _) =>
        {
            var content = new ByteArrayContent(jpeg);
            content.Headers.ContentType = new("image/jpeg");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        window.SetValue(CoverImage.ImageClientProperty, pictures);
        var site = window.Accounts.Import(AccountImport.FromText(Authorization), false);
        var board = window.Board;
        var tasks = Find<TaskView>(window, "TaskPage");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        var consent = Find<CheckBox>(panel, "RoomTitle");
        var preview = Find<TextBlock>(panel, "NamePreview");
        var confirm = Find<Button>(window, "ConfirmButton");
        board.Add(Link, site);
        await board.WaitForIdleAsync();
        await Settle();
        var card = board.Cards.Single();
        card.Selected = card.Formats.First(f => f.Container == "HLS");
        Click(ActionButton(tasks, card, "RecordButton"));
        await RequireStartAsync(panel, confirm, "review room filename");
        Assert.True(consent.IsVisible && consent.IsChecked == false && preview.Text.Contains("授权直播 #01"),
            "no title disclosure by default");
        consent.IsChecked = true;
        string name = preview.Text;
        Assert.True(name.Contains(Title) && name.EndsWith(".mkv") && !name.Contains(Author) &&
            !name.Contains("local-only"), "recording name from the room title only");
        Find<RadioButton>(panel, "Mp4").IsChecked = true;
        Assert.Equal(Path.ChangeExtension(name, ".mp4"), preview.Text, "MP4 preview matches selected extension");
        Find<RadioButton>(panel, "Mkv").IsChecked = true;
        await Settle();
        CaptureElement(Find<StackPanel>(panel, "NameBlock"), snapshots, "recording-name", 1.5,
            (Brush)window.FindResource("Surface"));
        Find<RadioButton>(panel, "Timed").IsChecked = true;
        Find<TextBox>(panel, "Minutes").Text = "0";
        Find<TextBox>(panel, "Seconds").Text = "3";
        Click(confirm);
        await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(25));
        var store = new HistoryStore(settings.HistoryDirectory);
        var item = store.Load().Entries.Single();
        Assert.True(item.Playable && item.Title == Title && item.NameTime != null &&
            Path.GetFileName(item.FilePath) == name && File.Exists(item.FilePath) && preview.Text == "",
            "authorized preview equals the actual file after finalization and history reload: " + item.Message);
        await signal.DecodeAsync(item.FilePath!);
        var logs = string.Join('\n', window.Session.Snapshot().Lines.Concat(window.Session.Since(0).Select(s => s.Line)));
        Assert.True(!logs.Contains(Title) && !logs.Contains(Author) && !logs.Contains("local-only") &&
            !logs.Contains("bilivideo") && !logs.Contains(AccountChecks.Dummy), "opt-in stays out of logs");
        Assert.True(!settings.Load(out _).UseAuthorizedRoomTitle && store.TryClear(item) && File.Exists(item.FilePath),
            "one-time opt-in, clearing history leaves the named recording intact");
        Assert.Passed("authorized WPF room name matches a decoded MKV, history path, log redaction and metadata-only cleanup");

        Find<RadioButton>(window, "ShowSettings").IsChecked = true;
        await Settle();
        var settingsPage = Find<SettingsView>(window, "SettingsPage");
        var change = Find<CheckBox>(settingsPage, "RoomTitleSwitch");
        change.IsChecked = true;
        window.Settings.Discard();
        Assert.True(change.IsChecked == false && !window.Settings.HasChanges, "discard title preference");
        change.IsChecked = true;
        change.BringIntoView();
        await Settle();
        Assert.True(window.Settings.RoomTitleDraft && window.Settings.HasChanges, "staged opt-in");
        Capture(window, snapshots, "room-title-setting");
        Click(Find<Button>(settingsPage, "SaveButton"));
        Assert.True(new SettingsViewModel(settings).UseAuthorizedRoomTitle, "explicit opt-in survives restart");
        Find<RadioButton>(window, "ShowTasks").IsChecked = true;
        board.Add("https://live.bilibili.com/23456\nhttps://live.bilibili.com/34567", site);
        await board.WaitForIdleAsync();
        foreach (var c in board.Cards) c.Selected = c.Formats.First(f => f.Container == "FLV");
        await Settle();
        Click(Find<Button>(tasks, "StartAllButton"));
        await RequireStartAsync(panel, confirm, "review multiple room names");
        var rows = Find<ItemsControl>(panel, "BatchItems").Items.Cast<RecordingCandidate>().ToArray();
        Assert.True(rows.Length == 3 && consent.IsChecked == true && rows[0].FileName.Contains(Title) &&
            rows[1].FileName.Contains("读书会") && !rows[1].FileName.Contains('/') && !rows[1].FileName.Contains('?') &&
            rows[2].FileName.Contains("授权直播 #03"), "one title per row, fallback if room has no title");
        foreach (var row in rows)
        {
            var request = panel.CreateRequest(row, out _)!;
            Assert.Equal(row.FileName, request.Name!.Preview(request.Title, request.Container), "batch name contract");
        }
        consent.IsChecked = false;
        Assert.True(rows.All(r => r.FileName.Contains("授权直播")), "anonymous override in a batch");
        Click(Find<Button>(window, "CancelButton"));
        Assert.True(settings.Load(out _).UseAuthorizedRoomTitle && store.Load().Entries.Count == 0,
            "cancel does not change preference or create history");
        window.Close();
        await Until(() => !window.IsVisible, "close recording name window");
        Assert.Passed("authorized naming preference, discard, per-room batch preview, missing-title fallback and anonymous override");
    }
}
