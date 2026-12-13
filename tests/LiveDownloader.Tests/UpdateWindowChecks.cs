using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Updates;
using static LiveDownloader.Tests.RecordingWindowChecks;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static class UpdateWindowChecks
{
    public static async Task RunAsync(string root, string tool, string candidate, UpdateChecks.Fixture sample,
        string? snapshots)
    {
        var source = new UpdateChecks.Source(sample, candidate);
        var parser = new ParserInstallation(tool, source);
        var store = new PreferenceStore(Path.Combine(root, "更新设置", "prefs.json"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = CreateWindow(store, new FakeProbe(async (_, cancellation) =>
        {
            started.TrySetResult();
            await hold.Task.WaitAsync(cancellation);
            return StreamInfo.Failed;
        }), updates: parser);
        var updates = window.Updates;
        var settings = Find<SettingsView>(window, "SettingsPage");
        var tasks = Find<TaskView>(window, "TaskPage");
        var check = Find<Button>(settings, "UpdateButton");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var showSettings = Find<RadioButton>(window, "ShowSettings");
        var showTasks = Find<RadioButton>(window, "ShowTasks");
        var banner = Find<Button>(window, "UpdateBannerButton");

        await updates.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(source.Requests == 0 && updates.Current == YtDlpProbe.Version, "no network at startup");
        showSettings.IsChecked = true;
        await Settle();
        Capture(window, snapshots, "update-settings");
        source.Offline = true;
        Click(check);
        await Until(() => updates.Failed, "offline failure");
        Assert.True(updates.Description.Contains("网络"), "safe network error");
        Capture(window, snapshots, "update-failed");
        source.Offline = false;
        // A different window can be reading the executable as the offer arrives. The first
        // button caption is not proof that a download did or didn't happen.
        using (parser.EnterUse())
        {
            Click(confirm);
            await Until(() => updates.Phase == UpdatePhase.Available, "retry release query");
            Assert.Equal("空闲时更新", updates.ConfirmText, "offer detects a concurrent reader");
            Assert.Equal(0, source.Downloads, "checking while busy must not download");
        }
        await Until(() => updates.ConfirmText == "立即更新", "button refreshed after releasing the reader");
        Assert.Equal("立即更新", confirm.Content, "idle offer button");
        Assert.Equal(0, source.Downloads, "becoming idle must not accept an offer");
        Capture(window, snapshots, "update-available", 1.75);
        // Acquire a new lease between displaying the idle offer and pressing its button.
        // A changed action needs a second, explicit confirmation.
        using (parser.EnterUse())
        {
            Click(confirm);
            Assert.Equal(UpdatePhase.Available, updates.Phase, "changed offer still needs confirmation");
            Assert.Equal("空闲时更新", confirm.Content, "busy action replaces the stale offer");
            Assert.Equal(0, source.Downloads, "stale confirmation must not download");
        }
        await Until(() => updates.ConfirmText == "立即更新", "idle action returns without scheduling");
        Assert.Passed("WPF reader enters and leaves while update is offered, no download or scheduling on a stale confirmation");
        Click(cancel);
        Assert.True(!confirm.IsVisible && source.Downloads == 0, "deferring doesn't install");
        window.Board.Add("https://example.test/hold");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Click(check);
        Assert.Equal("空闲时更新", updates.ConfirmText, "busy choice");
        Click(confirm);
        showTasks.IsChecked = true;
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Assert.True(updates.Waiting && tasks.IsEnabled && banner.IsVisible, "available tasks during wait");
        Capture(window, snapshots, "update-waiting");
        Click(banner);
        await updates.Completion;
        Assert.True(!updates.Waiting && source.Downloads == 0 && window.Board.HasBusy, "cancellation keeps parser running");

        showSettings.IsChecked = true;
        Click(check);
        await Until(() => updates.Phase == UpdatePhase.Available, "queue another update");
        await Settle();
        Capture(window, snapshots, "update-busy");
        source.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(confirm);
        Assert.True(updates.Waiting, "second request queued");
        using (parser.EnterUse())
        {
            hold.SetResult();
            await window.Board.WaitForIdleAsync();
            await Task.Delay(600);
            Assert.True(updates.Waiting && source.Downloads == 0, "external window still using parser");
        }
        await Until(() => updates.Installing && updates.Percent == 42, "start after last lease");
        showTasks.IsChecked = true;
        await Settle();
        Assert.True(!tasks.IsEnabled && banner.IsEnabled, "new tasks disabled, update controls available");
        Click(banner);
        await Settle();
        Capture(window, snapshots, "update-installing");
        Click(confirm);
        source.Hold.SetResult();
        await updates.Completion.WaitAsync(TimeSpan.FromSeconds(45));
        await Settle();
        Assert.True(updates.Phase == UpdatePhase.Done && updates.Current == sample.Version &&
            tasks.IsEnabled && !banner.IsVisible, $"task access restored: {updates.Description}");
        Assert.Passed("WPF manual check, network retry, defer, cancel waiting, overlapping readers and background update");

        window.Width = 1160;
        window.Height = 750;
        showSettings.IsChecked = true;
        await Settle();
        Capture(window, snapshots, "update-done");
        Click(check);
        await Until(() => updates.Phase == UpdatePhase.Current, "no newer version");
        await Settle();
        Capture(window, snapshots, "update-current");
        Click(confirm);
        Assert.True(!confirm.IsVisible && source.Downloads == 1, "latest version not downloaded twice");
        string log = string.Join('\n', window.Session.Snapshot().Lines);
        Assert.True(log.Contains(sample.Version) && log.Contains("更新完成") && log.Contains("已取消等待") &&
            !log.Contains("must-not-leak") && !log.Contains(root) && !log.Contains("https://"), "private update logs");

        source.Release = new StableRelease("2099.01.01", sample.Size);
        source.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(check);
        await Until(() => updates.Phase == UpdatePhase.Available && updates.ConfirmText == "立即更新",
            "next update available while idle");
        Assert.Equal(1, source.Downloads, "new offer alone must not trigger a download");
        Click(confirm);
        await Until(() => updates.Installing && updates.Percent == 42, "manual apply now");
        window.Close();
        await Until(() => !window.IsVisible, "shutdown during download");
        var reopened = new ParserInstallation(tool);
        await reopened.RefreshAsync(default);
        Assert.True(reopened.Version == sample.Version && !reopened.IsInUse() &&
            !Directory.EnumerateFiles(Path.GetDirectoryName(tool)!, "*.tmp", SearchOption.AllDirectories).Any(),
            "closing during update leaves previous release");
        Assert.Passed("WPF immediate install, latest status, sanitized logs, close-mid-download and restart");
    }
}
