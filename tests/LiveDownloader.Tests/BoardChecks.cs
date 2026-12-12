using LiveDownloader.App.ViewModels;
using LiveDownloader.Core;

namespace LiveDownloader.Tests;

internal static class BoardChecks
{
    public static async Task RunAsync()
    {
        int calls = 0;
        int active = 0;
        var live = new StreamInfo(ProbeState.Live, "", "测试直播", Formats:
            [new("720", null, 1280, 720, 30, "", "H.264", "HLS", 1, 2000)]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new FakeProbe(async (link, token) =>
        {
            int concurrency = Interlocked.Increment(ref active);
            try
            {
                Interlocked.Increment(ref calls);
                if (concurrency == 2) started.TrySetResult();
                await release.Task.WaitAsync(token);
                if (link.Host == "fail.test") throw new IOException("sensitive exception");
                return live;
            }
            finally { Interlocked.Decrement(ref active); }
        });
        var board = new TaskBoard(probe, () => 1080, 2);

        Assert.True(board.Add("\r\n  ") != null, "empty submission");
        Assert.True(board.Add(string.Join('\n', Enumerable.Repeat("https://a.test", 21))) != null, "batch limit");
        Assert.Equal(0, board.AllCount, "rejected batch must be atomic");
        Assert.True(board.Add("""
        https://ok.test/1
        https://fail.test/2
        https://ok.test/3
        https://ok.test/1#new
        bad
        https://ok.test/4
        """) == null, "valid batch");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(2, calls, "parallel limit");
        Assert.Equal(4, board.BusyCount, "queued + active count");
        Assert.Equal(ProbeState.Duplicate, board.Cards[3].State, "duplicate detection");
        Assert.Equal(ProbeState.Invalid, board.Cards[4].State, "invalid input isolation");
        Assert.Equal("bad", board.Cards[4].EditValue, "simple typos should be editable");
        board.Cancel(board.Cards[2]);
        release.TrySetResult();
        await board.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, calls, "queued cancellation and duplicate suppression");
        Assert.Equal(ProbeState.Cancelled, board.Cards[2].State, "queued cancellation");
        Assert.Equal(ProbeState.Failed, board.Cards[1].State, "exception isolation");
        Assert.True(!board.Cards[1].Message.Contains("sensitive"), "unsafe exception text");
        Assert.Equal(2, board.ReadyCount, "independent successes");
        Assert.True(board.Cards[0].FormatHint.Contains("回退"), "default fallback hint");
        board.Filter = TaskGroup.Attention;
        Assert.Equal(4, board.View.Cast<TaskCard>().Count(), "filtered errors");
        board.Edit(board.Cards[4], "https://fixed.test/1");
        board.Retry(board.Cards[2]);
        await board.WaitForIdleAsync();
        Assert.Equal(2, board.View.Cast<TaskCard>().Count(), "refresh filtered list");
        board.Remove(board.Cards[0]);
        board.Retry(board.Cards.Single(c => c.State == ProbeState.Duplicate));
        await board.WaitForIdleAsync();
        Assert.Equal(4, board.ReadyCount, "a duplicate can be retried after removal");
        Assert.Passed("mixed submission, task isolation, retry, deduplication, filtering and bounded concurrency");

        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempt = 0;
        var stubborn = new FakeProbe(async (_, _) =>
        {
            if (Interlocked.Increment(ref attempt) != 1) return live;
            running.TrySetResult();
            await late.Task;
            return StreamInfo.Failed;
        });
        var retry = new TaskBoard(stubborn, () => 0);
        retry.Add("https://retry.test");
        await running.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var card = retry.Cards.Single();
        retry.Cancel(card);
        retry.Retry(card);
        await Task.Delay(50);
        late.TrySetResult();
        await retry.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(ProbeState.Live, card.State, "cancelled result overwrote the newest attempt");
        Assert.Passed("late responses cannot replace retry results");

        var slow = new TaskBoard(new FakeProbe(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return live;
        }), () => 0);
        slow.Add(string.Join('\n', Enumerable.Range(0, 20).Select(x => $"https://wait.test/{x}")));
        slow.Remove(slow.Cards[0]);
        slow.CancelAll();
        await slow.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(slow.Cards.All(c => c.State == ProbeState.Cancelled) && slow.AllCount == 19, "cancel all");
        Assert.Passed("remove active, cancel queued and active tasks, drain on exit");
    }
}
