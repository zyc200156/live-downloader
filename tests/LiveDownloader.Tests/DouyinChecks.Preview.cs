using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiveDownloader.App;
using LiveDownloader.App.Controls;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Douyin;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static partial class DouyinChecks
{
    private const string CoverOne = "https://p3-webcast-sign.douyinpic.com/demo.image?signature=local-only";
    private const string CoverTwo = "https://p11-webcast-sign.douyinpic.com/demo.image?signature=local-only";
    private const string RoomTitle = "山间电台 · 午后音乐会";
    private const string Author = "松风工作室";

    private static string PreviewPage(string[] covers, string? title = RoomTitle, string? owner = Author,
        bool restricted = false) => JsonSerializer.Serialize(new
        {
            roomStore = new { roomInfo = new { web_rid = Number, anchor = new { nickname = "备用主播名" },
                room = new { id_str = "234", status = 2, title, owner = new { nickname = owner },
                    is_private = restricted, cover = new { url_list = covers }, stream_url = BitrateMap() } } }
        });

    private static void CheckRoomPreview()
    {
        string[] invalid = ["https://127.0.0.1/a", "https://www.douyinpic.com/a", "https://p3.douyinpic.com/a",
            "https://p1-webcast-sign.douyinpic.com.example.test/a", CoverOne.Replace("https:", "http:"),
            CoverOne.Replace("p3-", "p3.x-"), CoverOne.Replace("//", "//test@"), CoverOne + "#bad",
            CoverOne.Replace(".com/", ".com:444/"), Hls, "file:///C:/hidden"];
        foreach (var url in invalid)
            Assert.True(!DouyinLink.CoverHost(new Uri(url)), "only HTTPS cover hosts");
        var page = PreviewPage([invalid[0], CoverOne, CoverOne, CoverTwo, CoverOne.Replace("p3-", "p20-")]);
        var preview = DouyinPage.Read(page, Number, true);
        Assert.True(preview.Title == null && preview.Channel == null && preview.Thumbnail == null &&
            preview.Preview is { Title: RoomTitle, Channel: Author, Covers.Count: 2 } details &&
            details.Covers[0].AbsoluteUri == CoverOne && details.Covers[1].AbsoluteUri == CoverTwo &&
            !DouyinLink.MediaHost(details.Covers[0]), "two distinct cover candidates, presentation separate from history");
        string serialized = JsonSerializer.Serialize(preview);
        Assert.True(!serialized.Contains("Preview") && !serialized.Contains("local-only") &&
            !preview.ToString().Contains(RoomTitle) && !preview.ToString().Contains(Author) &&
            !preview.ToString().Contains("local-only"), "no private display in record dumps");
        var fallback = DouyinPage.Read(PreviewPage(invalid, "https://example.test", "Cookie: demo"), Number, true);
        Assert.True(fallback.Preview is { Title: null, Channel: "备用主播名", Covers.Count: 0 } &&
            fallback.Formats?.Count == 8, "unsafe fields and missing images leave choices intact");
        Assert.True(DouyinPage.Read(PreviewPage([CoverOne], restricted: true), Number, true).Preview == null &&
            DouyinPage.Read(page, "789", false).Preview == null, "no restricted or unrelated preview");
        Assert.Passed("Douyin room-only preview, metadata fallback, bounded image host selection and serialization privacy");
    }

    // Generated locally so neither the test nor its snapshots need a real person's photo.
    private static byte[] Poster()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(62, 103, 148), Color.FromRgb(255, 194, 127), 90),
                null, new Rect(0, 0, 640, 360));
            dc.DrawEllipse(Brushes.PapayaWhip, null, new Point(448, 145), 60, 60);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(85, 103, 131)), null,
                Geometry.Parse("M0 260 L170 95 290 220 340 180 520 274 640 160 640 360 0 360Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(26, 65, 86)), null,
                Geometry.Parse("M0 216 L120 252 235 193 435 310 640 180 640 360 0 360Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(14, 40, 52)), null,
                Geometry.Parse("M0 245 L250 299 398 282 530 312 640 275 640 360 0 360Z"));
        }
        var pixels = new RenderTargetBitmap(640, 360, 96, 96, PixelFormats.Pbgra32);
        pixels.Render(visual);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private sealed class PreviewRecorder : IRecorder
    {
        public Task<RecordingOptions> CheckAsync(LinkInput input, StreamFormat format, CancellationToken cancellation) =>
            Task.FromResult(new RecordingOptions(true, null, false, "测试"));
        public Task<RecordingResult> RecordAsync(RecordingRequest request, IProgress<RecordingProgress> progress,
            CancellationToken stop) => Task.FromResult(new RecordingResult(Guid.NewGuid(), DateTimeOffset.Now, request.Title,
                request.Format.Label, null, RecordingOutcome.Stopped, TimeSpan.Zero, 0, "测试"));
    }

    private static async Task PreviewWindowAsync(string root, string? snapshots)
    {
        var settings = new PreferenceStore(Path.Combine(root, "抖音任务卡", "prefs.json"));
        Assert.True(settings.TrySave(new(root, 0), out _), "preview settings");
        int calls = 0, leaks = 0;
        var jpeg = Poster();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool stall = false;
        using var images = new HttpClient(new Handler(async (request, token) =>
        {
            Interlocked.Increment(ref calls);
            if (request.Headers.Contains("Cookie") || request.Headers.Authorization != null ||
                request.Headers.Referrer != null || request.RequestUri?.AbsoluteUri is not (CoverOne or CoverTwo))
                Interlocked.Increment(ref leaks);
            if (stall)
            {
                waiting.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { stopped.TrySetResult(); }
            }
            if (request.RequestUri?.AbsoluteUri == CoverOne) return Redirect("https://other.example.test/");
            var content = new ByteArrayContent(jpeg);
            content.Headers.ContentType = new("image/jpeg");
            return new(HttpStatusCode.OK) { Content = content };
        }));
        string page = PreviewPage([CoverOne, CoverTwo]);
        using var rooms = new HttpClient(new Handler((_, _) => Task.FromResult(PageReply(page))));
        var probe = new YtDlpProbe("unused.exe") { Rooms = new DouyinProbe(rooms) };
        var window = CreateWindow(settings, probe, new PreviewRecorder());
        window.SetValue(CoverImage.ImageClientProperty, images);
        var site = window.Accounts.Import(AccountImport.FromText(AccountText), false);
        var board = window.Board;
        var tasks = Find<TaskView>(window, "TaskPage");
        var confirm = Find<Button>(window, "ConfirmButton");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        await Settle();
        board.Add(Room);
        await board.WaitForIdleAsync();
        await Settle();
        var card = board.Cards.Single();
        CoverImage Cover() => CardPart<CoverImage>(tasks, card, "RoomCover");
        await Until(() => Cover().Background is ImageBrush, "public cover");
        Assert.True(card.Title == RoomTitle && card.Source.Contains(Author) && card.CanRecord &&
            card.RecordingTitle == RoomTitle && calls == 2 && leaks == 0 &&
            Cover().Background is ImageBrush { ImageSource: BitmapSource { IsFrozen: true, PixelWidth: 480 } },
            "fallback JPEG renders on the public card without sending authorization");
        Capture(window, snapshots, "douyin-public-cover");
        board.Edit(card, Room, site);
        await board.WaitForIdleAsync();
        await Settle();
        await Until(() => Cover().Background is ImageBrush, "account cover");
        Assert.True(card.Title == RoomTitle && card.Source.Contains(Author) && card.Source.Contains(site.Number) &&
            card.CanRecord && card.RecordingTitle == "授权直播 #01" && calls == 4 && leaks == 0,
            "authorized task shows room info without adding it to the recording title");
        Capture(window, snapshots, "douyin-account-cover", 1.75);
        CaptureElement(CardPart<Border>(tasks, card, "CardFrame"), snapshots, "douyin-room-preview", 1.5);
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Capture(window, snapshots, "douyin-cover-compact");
        Click(ActionButton(tasks, card, "RecordButton"));
        await RequireStartAsync(panel, confirm, "room preview preflight");
        Click(confirm);
        await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var history = new HistoryStore(settings.HistoryDirectory).Load();
        Assert.True(history.Entries.Single().Title == "授权直播 #01", "private recording title persisted");
        var log = string.Join('\n', window.Session.Snapshot().Lines.Concat(window.Session.Since(0).Select(s => s.Line)));
        foreach (string hidden in new[] { RoomTitle, Author, site.Number, "douyinpic.com", "local-only", Number })
            Assert.True(!log.Contains(hidden), "room and image fields kept out of logs");
        stall = true;
        board.Retry(card);
        await board.WaitForIdleAsync();
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(4));
        page = PreviewPage([], "另一场直播");
        board.Retry(card);
        await board.WaitForIdleAsync();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await Settle();
        Assert.True(Cover().Background == null && card.Title == "另一场直播" && card.CanRecord && leaks == 0,
            "no stale picture, slow request cancelled, no cover needed to record");
        window.Accounts.Remove(site);
        board.InvalidateAccounts();
        await Settle();
        Assert.True(card.State == ProbeState.LoginRequired && card.Thumbnail == null &&
            !card.Source.Contains(Author) && card.Title != "另一场直播", "account removal clears room details");
        window.Close();
        await Until(() => !window.IsVisible, "close room preview window");
        Assert.Passed("WPF Douyin public and authorized title, author, JPEG failover, in-flight cancellation and anonymous history");
    }
}
