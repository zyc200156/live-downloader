using System.Text.Json;
using LiveDownloader.App.ViewModels;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class BatchChecks
{
    public static async Task RunAsync(string root)
    {
        var path = Path.Combine(root, "legacy.json");
        var store = new PreferenceStore(path);
        File.WriteAllText(path, JsonSerializer.Serialize(new { DirectoryPath = root, DefaultHeight = 720, DefaultContainer = 1 }));
        Assert.Equal(new Preferences(root, 720, RecordingContainer.Mp4, 4), store.Load(out var warning), "migration");
        Assert.True(warning == null, "missing limit on old profiles is valid");
        foreach (int limit in Enumerable.Range(1, 6))
        {
            Assert.True(store.TrySave(new(root, 0, RecordingLimit: limit), out _), "accepted limit");
            Assert.Equal(limit, store.Load(out _).RecordingLimit, "limit retained");
        }
        foreach (int limit in new[] { -1, 0, 7, 100 })
        {
            Assert.True(!store.TrySave(new(root, 0, RecordingLimit: limit), out _), "invalid limit");
            Assert.Equal(6, store.Load(out _).RecordingLimit, "failed save is atomic");
        }
        Assert.Passed("preferences migrate old profiles, persist 1 to 6 and reject other limits");

        StreamFormat high = new("A", null, 1920, 1080, 60, "", "H.264", "HLS", 2, 5120);
        var fractional = high with { VideoId = "B", Fps = 60000d / 1001 };
        Assert.True(fractional.Label.Contains("59.94 fps") && fractional.DisplayFps == 59.94 &&
            (high with { Fps = 29.125 }).DisplayFps == 29.13, "same rounding in visible labels and matching");
        var low = high with { VideoId = "C", Height = 720, Width = 1280, Fps = 30 };
        var unknown = low with { VideoId = "D", Fps = null };
        var probe = new FakeProbe((link, _) => Task.FromResult(new StreamInfo(ProbeState.Live, "", "Channel",
            Formats: link.Address.AbsolutePath switch
            {
                "/1" => [high, fractional, low],
                "/2" => [fractional, low],
                "/3" => [unknown],
                _ => [high]
            })));
        var board = new TaskBoard(probe, () => 720);
        board.Add("https://stream.test/1\nhttps://stream.test/2\nhttps://stream.test/3\nbad");
        await board.WaitForIdleAsync();
        var cards = board.Cards;
        board.Filter = TaskGroup.Attention;
        var filter = new BatchFilter(board.Pending);
        Assert.Equal(3, filter.Rows.Count, "scope includes pending tasks on other tabs, excludes invalid");
        filter.Height = filter.Heights.Single(c => c.Value == 1080);
        filter.Rate = filter.Rates.Single(c => c.Value == 60);
        Assert.Equal(1, filter.MatchedCount, "59.94 is not 60");
        Assert.True(cards.All(c => c.Selected is null || c.Selected.Height == 720), "preview is non-mutating");
        filter.Rate = filter.Rates.Single(c => c.Value == 59.94);
        Assert.True(filter.Rows.Take(2).All(row => row.Match == fractional), "both fractional renditions");
        Assert.Equal((2, 1, 0), filter.Apply(board), "apply counts");
        Assert.True(cards[2].Selected == unknown && cards[2].BatchNote.Contains("1080p"), "retain unavailable");
        var fps = new BatchFilter(board.Pending);
        fps.Rate = fps.Rates.Single(c => c.Value == 30);
        Assert.True(fps.Rows[2].Reason.Contains("未知"), "unknown fps is not an explicit rate");
        cards[0].Selected = high;
        board.Remove(cards[1]);
        board.Add("https://stream.test/4");
        await board.WaitForIdleAsync();
        Assert.Equal((0, 1, 2), fps.Apply(board), "removal and changed selection are skipped");
        Assert.True(cards[0].Selected == high && cards[^1].Selected == high && !cards[^1].HasBatchNote,
            "new arrival is outside preview");
        var none = new BatchFilter(board.Pending);
        none.Height = none.Heights.Single(c => c.Value == 2160);
        Assert.Equal((0, 3, 0), none.Apply(board), "no match retains all");
        cards[0].Selected = low;
        Assert.True(!cards[0].HasBatchNote, "manual selection clears old note");
        Assert.Passed("cross-tab batch preview, exact fractional FPS, unknown values, retained and stale cards");
    }
}
