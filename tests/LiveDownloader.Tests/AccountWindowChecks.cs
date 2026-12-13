using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static class AccountWindowChecks
{
    public static async Task RunAsync(string root, string? snapshots)
    {
        await FileImportChecks.CheckWindowAsync(root, snapshots);
        await DirectSessionAsync(root, snapshots);
        var store = new PreferenceStore(Path.Combine(root, "账号窗口", "prefs.json"));
        var file = Path.Combine(root, "private-source-415.txt");
        File.WriteAllText(file, AccountChecks.FileHeader + AccountChecks.SiteRow);
        int requests = 0;
        SiteAccount? sent = null;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new FakeProbe(async (input, token) =>
        {
            Interlocked.Increment(ref requests);
            sent = input.Account;
            if (input.Address.AbsolutePath == "/wait") await hold.Task.WaitAsync(token);
            return new StreamInfo(ProbeState.Live, "", Formats:
                [new("720", null, 1280, 720, 30, "", "H.264", "HLS", 1, 2000)]);
        });
        var window = CreateWindow(store, probe);
        var page = Find<AccountView>(window, "AccountPage");
        var tasks = Find<TaskView>(window, "TaskPage");
        var list = Find<ItemsControl>(page, "AccountList");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var remember = Find<CheckBox>(window, "RememberAccount");
        var detected = Find<TextBlock>(window, "AccountFileHint");
        var paste = Find<Button>(window, "PasteAccountButton");
        var quick = Find<Button>(window, "QuickImport");
        var fileMode = Find<RadioButton>(window, "FileMode");
        var picker = Find<Button>(window, "AccountFileButton");
        var choice = Find<ComboBox>(window, "AccountBox");
        var link = Find<TextBox>(window, "LinkBox");
        var sample = Find<Button>(page, "SampleAccountButton");
        var problem = Find<TextBlock>(window, "Validation");
        var show = Find<RadioButton>(window, "ShowAccounts");
        var showTasks = Find<RadioButton>(window, "ShowTasks");
        Button Replace(int index) => ActionButton(list, list.Items[index], "ReplaceAccountButton");
        Button Remove(int index) => ActionButton(list, list.Items[index], "RemoveAccountButton");
        show.IsChecked = true;
        await Settle();
        Assert.Equal("v" + typeof(AccountView).Assembly.GetName().Version!.ToString(3),
            Find<TextBlock>(window, "AppVersion").Text, "sidebar shows the executable version");
        Assert.True(page.IsVisible && list.Items.Count == 0, "accounts initially empty");
        Capture(window, snapshots, "accounts-empty");
        Click(Find<Button>(page, "ImportAccountButton"));
        await Settle();
        Assert.True(Find<PasswordBox>(window, "SessionValue").IsVisible && !remember.IsVisible,
            "default is direct authorization with no persistent option");
        Capture(window, snapshots, "accounts-direct");
        fileMode.IsChecked = true;
        await Settle();
        Assert.True(detected.Text.Contains("拖") && remember.IsChecked == false, "detect site and opt-in storage only");
        Capture(window, snapshots, "accounts-import");
        window.PickAuthorization = _ => null;
        Click(picker);
        Click(confirm);
        Assert.True(problem.IsVisible && list.Items.Count == 0, "cancelled file picker has no side effects");
        Click(cancel);
        window.DropAuthorization([file, file]);
        Assert.True(problem.IsVisible && !window.Accounts.Items.Any(), "multiple files rejected");
        window.DropAuthorization([file]);
        Assert.True(detected.Text.Contains("YouTube") && !window.Accounts.Items.Any(), "drop only previews the site");
        window.ReadAuthorizationText = () => AccountChecks.JsonFile;
        Click(paste);
        Assert.True(detected.Text.Contains("哔哩哔哩") && !problem.IsVisible, "explicit paste replaces the preview");
        window.ReadAuthorizationText = () => "bad-" + AccountChecks.Dummy;
        Click(paste);
        Assert.True(problem.IsVisible && !problem.Text.Contains(AccountChecks.Dummy), "invalid paste private");
        Click(confirm);
        Assert.True(problem.IsVisible && !window.Accounts.Items.Any(), "no accidental reuse after invalid paste");
        window.PickAuthorization = _ => file;
        Click(picker);
        Assert.True(detected.Text.Contains("YouTube") && !detected.Text.Contains("private-source"), "file name hidden");
        await Settle();
        Capture(window, snapshots, "accounts-detect");
        remember.IsChecked = true;
        Click(confirm);
        var saved = window.Accounts.Items.Single();
        Assert.True(saved.Remembered && saved.Site == AccountSite.YouTube, "remembering authorized file");
        await Settle();
        Click(Replace(0));
        Assert.True(Find<TextBlock>(window, "PlatformHint").Text.Contains("YouTube") && remember.IsChecked == false,
            "site locked on replace");
        window.ReadAuthorizationText = () => AccountChecks.JsonFile;
        Click(paste);
        Assert.True(problem.IsVisible && problem.Text.Contains("不匹配") && saved.Available, "reject wrong replacement");
        window.PickAuthorization = _ => Path.Combine(root, "gone.txt");
        Click(picker);
        Click(confirm);
        Assert.True(problem.IsVisible && !problem.Text.Contains("gone.txt") && saved.Available, "failed replacement preserves account");
        Click(cancel);
        Click(sample);
        await Settle();
        Capture(window, snapshots, "accounts-sample");
        Click(confirm);
        var temporary = window.Accounts.Items.Last();
        Assert.True(temporary.IsSample && !temporary.Remembered && temporary.Available, "test account is session-only");
        Click(sample);
        Find<ComboBox>(window, "SampleTerm").SelectedIndex = 2;
        Click(confirm);
        await Settle();
        Assert.True(window.Accounts.Items.Last().Expired && list.Items.Count == 3, "expired visible");
        Click(Remove(2));
        await Settle();
        Capture(window, snapshots, "accounts-remove");
        Click(cancel);
        await Settle();
        Capture(window, snapshots, "accounts");
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Capture(window, snapshots, "accounts-small");
        Assert.True(Remove(0).TransformToAncestor(window).Transform(new Point(Remove(0).ActualWidth, 0)).X < window.ActualWidth,
            "remove action reachable");
        Click(Replace(2));
        Click(confirm);
        Assert.True(window.Accounts.Items.Last().Available, "re-import expired test account");
        await Settle();
        Click(Remove(2));
        Click(confirm);
        Assert.Equal(2, window.Accounts.Items.Count, "explicit removal");
        showTasks.IsChecked = true;
        await Settle();
        Click(Find<Button>(tasks, "AddButton"));
        await Settle();
        Assert.True(choice.SelectedIndex == 0 && choice.Items.Count == 3, "public default on add");
        var dialog = Find<ScrollViewer>(window, "DialogBody");
        Assert.True(dialog.ScrollableHeight == 0, "test buttons fully visible without scrolling");
        Capture(window, snapshots, "accounts-add-small");
        choice.SelectedIndex = 2;
        link.Text = "https://www.youtube.com/live/1";
        Click(confirm);
        Assert.True(problem.IsVisible && requests == 0, "cannot apply test identity to real site");
        choice.SelectedIndex = 1;
        link.Text += "\nhttps://live.bilibili.com/10";
        Click(confirm);
        await window.Board.WaitForIdleAsync();
        var first = window.Board.Cards.First();
        Assert.True(first.CanRecord && sent == saved && first.Source.Contains(saved.Number) && requests == 1 &&
            window.Board.Cards[1].State == ProbeState.LoginRequired, "only matching platform reaches probe");
        window.Board.Retry(first);
        await window.Board.WaitForIdleAsync();
        Assert.True(requests == 2 && sent == saved, "retry keeps selected account");
        window.Width = 1160;
        window.Height = 750;
        await Settle();
        Capture(window, snapshots, "accounts-tasks");
        Click(ActionButton(tasks, first, "EditButton"));
        Assert.Equal(1, choice.SelectedIndex, "editing preserves choice");
        await Settle();
        Capture(window, snapshots, "accounts-edit", 1.25);
        string before = link.Text;
        Click(quick);
        fileMode.IsChecked = true;
        Click(paste);
        Click(cancel);
        Assert.True(link.IsVisible && link.Text == before && choice.SelectedIndex == 1 && window.Accounts.Items.Count == 2,
            "cancel import returns to editor with the previous link and account");
        Click(cancel);
        Click(Find<Button>(tasks, "AddButton"));
        Assert.Equal(0, choice.SelectedIndex, "add never inherits selection from other tasks");
        choice.SelectedIndex = 1;
        link.Text = "https://live.bilibili.com/1";
        Click(quick);
        fileMode.IsChecked = true;
        Click(paste);
        Assert.True(remember.IsChecked == false && confirm.Content.ToString() == "导入并选用", "explicit quick import");
        Click(confirm);
        await Settle();
        Assert.True(link.Text == "https://live.bilibili.com/1" && choice.SelectedIndex == 3 &&
            choice.SelectedItem!.ToString()!.Contains("哔哩哔哩") && !window.Accounts.Items.Last().Remembered,
            "links retained and account selected");
        Capture(window, snapshots, "accounts-quick");
        Click(confirm);
        await window.Board.WaitForIdleAsync();
        Assert.True(sent == window.Accounts.Items.Last(), "quick import reaches matching probe");
        Click(Find<Button>(tasks, "AddButton"));
        Assert.True(choice.SelectedIndex == 0, "quick selection not inherited");
        choice.SelectedIndex = 1;
        link.Text = "https://www.youtube.com/wait";
        Click(confirm);
        await Settle();
        CheckSpacing(tasks, window.Board.Cards.Single(c => c.IsBusy), "ParseProgress");
        Capture(window, snapshots, "progress-parse");
        show.IsChecked = true;
        await Settle();
        Click(Remove(0));
        Assert.True(!confirm.IsVisible && saved.Available, "no local removal while a task is busy");
        hold.SetResult();
        await window.Board.WaitForIdleAsync();
        Click(Replace(0));
        window.PickAuthorization = _ => file;
        Click(picker);
        remember.IsChecked = true;
        Click(confirm);
        Assert.True(saved.Revoked && !first.CanRecord && !first.HasFormats, "clear ready formats for replaced accounts");
        int seen = requests;
        window.Board.Retry(first);
        await window.Board.WaitForIdleAsync();
        Assert.True(requests == seen && first.State == ProbeState.LoginRequired, "revoked retry cannot switch to public");
        showTasks.IsChecked = true;
        await Settle();
        Click(ActionButton(tasks, first, "EditButton"));
        Assert.Equal(-1, choice.SelectedIndex, "no implicit selection after replacing account");
        Click(confirm);
        Assert.True(problem.IsVisible, "must explicitly reselect");
        choice.SelectedIndex = 0;
        Click(confirm);
        await window.Board.WaitForIdleAsync();
        Assert.True(first.CanRecord && sent == null, "explicit return to public");
        string logs = string.Join('\n', window.Session.Snapshot().Lines.Concat(window.Session.Since(0).Select(x => x.Line)));
        foreach (string secret in new[] { "private-source", "gone.txt", AccountChecks.Dummy, saved.Number, ".youtube.com" })
            Assert.True(!logs.Contains(secret), "account data in log");
        window.Close();
        await Until(() => !window.IsVisible, "closing accounts window");
        Assert.True(temporary.Revoked, "session discarded on close");
        // Simulate an orphaned parser finishing after the next window starts.
        string pending = Path.Combine(store.AccountDirectory, "transient", Guid.NewGuid().ToString("N"));
        string working = Path.Combine(pending, "parser");
        PrivateFiles.EnsureFolder(working);
        var owner = File.Open(Path.Combine(pending, "in-use"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using var lease = owner;
        File.WriteAllText(Path.Combine(working, "session.txt"), "synthetic");
        var restarted = CreateWindow(store, probe);
        await Settle();
        Assert.True(restarted.Accounts.CleanupPending && !restarted.Accounts.HasWarning && Directory.Exists(working),
            "active parser not disturbed by startup");
        File.WriteAllText(Path.Combine(working, "session.txt"), "late synthetic write");
        owner.Dispose();
        var restored = restarted.Accounts.Items.Single();
        Assert.True(restored.Number == saved.Number && restored.Remembered && File.Exists(file), "only saved account restored");
        restarted.Accounts.Remove(restored);
        var shortLived = restarted.Accounts.CreateSample(DateTimeOffset.UtcNow.AddSeconds(2), false);
        var address = $"http://127.0.0.1:32555/{Guid.NewGuid():N}/sample.m3u8";
        restarted.Board.Add(address, shortLived);
        await restarted.Board.WaitForIdleAsync();
        var expiring = restarted.Board.Cards.Single();
        Assert.True(expiring.CanRecord, "unexpired task ready");
        await Until(() => expiring.State == ProbeState.LoginRequired, "expiry removes format with no user action");
        Assert.True(!expiring.HasFormats && !expiring.CanRecord, "no stale format after expiry");
        await Until(() => !restarted.Accounts.CleanupPending && !Directory.Exists(pending), "deferred orphan cleanup");
        Assert.Passed("new window skips active parser then cleans its late write automatically without a second restart");
        restarted.Close();
        await Until(() => !restarted.IsVisible, "closing restarted window");
        Assert.Passed("WPF import/cancel, mock expiry, safe rotation, add/edit/retry scope, busy guard, removal, opt-in restart");
    }

    private static async Task DirectSessionAsync(string root, string? snapshots)
    {
        var store = new PreferenceStore(Path.Combine(root, "直接授权窗口", "prefs.json"));
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = CreateWindow(store, new FakeProbe(async (_, token) =>
        {
            await hold.Task.WaitAsync(token);
            return new StreamInfo(ProbeState.Live, "", Formats:
                [new("720", null, 1280, 720, 30, "", "H.264", "HLS", 1, 2000)]);
        }));
        var page = Find<AccountView>(window, "AccountPage");
        var show = Find<RadioButton>(window, "ShowAccounts");
        var add = Find<Button>(page, "ImportAccountButton");
        var signOut = Find<Button>(page, "SignOutAllButton");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var input = Find<PasswordBox>(window, "SessionValue");
        var alert = Find<TextBlock>(window, "Validation");
        var direct = Find<RadioButton>(window, "DirectMode");
        var file = Find<RadioButton>(window, "FileMode");
        var guide = Find<Button>(window, "GuideButton");
        window.Width = 840;
        window.Height = 520;
        show.IsChecked = true;
        await Settle();
        Click(add);
        foreach (string invalid in new[] { AccountChecks.Dummy + "\nfoo", AccountChecks.Dummy + "\rbar", new string('x', 4106) })
        {
            window.ReadAuthorizationText = () => invalid;
            window.PasteSessionValue();
            Assert.True(input.Password.Length == 0 && alert.Text.Contains("未粘贴"), "reject pastes before truncation");
        }
        window.ReadAuthorizationText = () => AccountChecks.Dummy;
        window.PasteSessionValue();
        Assert.True(input.Password == AccountChecks.Dummy, "complete masked value");
        await Settle();
        Assert.True(input.IsVisible && !Find<CheckBox>(window, "RememberAccount").IsVisible &&
            input.ContextMenu is { Items.Count: 3 }, "private editor is masked, session-only and has a menu");
        Assert.True(Find<ScrollViewer>(window, "DialogBody").ScrollableHeight == 0, "direct input fits minimum window");
        Capture(window, snapshots, "accounts-masked", 1.75);
        Click(guide);
        await Settle();
        Assert.True(Find<Border>(window, "ImportGuide").IsVisible, "inline file guide");
        Capture(window, snapshots, "accounts-guide");
        Click(guide);
        file.IsChecked = true;
        Assert.True(input.Password == "", "switching method immediately clears the masked editor");
        window.ReadAuthorizationText = () => AccountChecks.JsonFile;
        Click(Find<Button>(window, "PasteAccountButton"));
        direct.IsChecked = true;
        input.Password = "pass;" + AccountChecks.Dummy;
        Click(confirm);
        Assert.True(alert.IsVisible && !alert.Text.Contains(AccountChecks.Dummy) && input.Password == "" &&
            window.Accounts.Items.Count == 0, "error neither reveals the value nor reuses previous data");
        input.Password = AccountChecks.Dummy;
        window.PendingSince = Environment.TickCount64 - 6 * 60_000;
        window.CheckSessionTimeouts();
        Assert.True(input.Password == "" && alert.Text.Contains("5 分钟"), "pending value timed out");
        input.Password = AccountChecks.Dummy;
        Click(cancel);
        Assert.True(input.Password == "" && window.Accounts.Items.Count == 0, "cancel destroys pending session");
        Assert.Passed("WPF direct session editor, masked text, compact layout, guide, cancel, timeout and method isolation");

        Find<RadioButton>(window, "ShowTasks").IsChecked = true;
        await Settle();
        Click(Find<Button>(Find<TaskView>(window, "TaskPage"), "AddButton"));
        var link = Find<TextBox>(window, "LinkBox");
        const string address = "https://live.bilibili.com/123";
        link.Text = address;
        Click(Find<Button>(window, "QuickImport"));
        input.Password = AccountChecks.Dummy;
        Click(confirm);
        var active = window.Accounts.Items.Single();
        Assert.True(active.Direct && !active.Remembered && input.Password == "" && link.Text == address &&
            Find<ComboBox>(window, "AccountBox").SelectedIndex == 1, "direct choice in editor");
        Click(confirm);
        show.IsChecked = true;
        await Settle();
        Click(Find<Button>(page, "SampleAccountButton"));
        Find<CheckBox>(window, "RememberAccount").IsChecked = true;
        Click(confirm);
        await Settle();
        long past = Environment.TickCount64 - 31 * 60_000L;
        active.LastUse = past;
        window.CheckSessionTimeouts();
        Click(signOut);
        Assert.True(!confirm.IsVisible && active.Available && active.LastUse > past, "busy prevents automatic and bulk logout");
        hold.SetResult();
        await window.Board.WaitForIdleAsync();
        Assert.True(window.Board.Cards.Single().CanRecord, "mock authorization ready");
        Capture(window, snapshots, "accounts-session-small");
        Click(signOut);
        Click(cancel);
        Assert.True(active.Available && window.Accounts.Items.Count == 2, "canceled bulk logout");
        active.LastUse = past;
        window.CheckSessionTimeouts();
        Assert.True(active.Revoked && window.Board.Cards.Single().State == ProbeState.LoginRequired &&
            !window.Board.Cards.Single().HasFormats && window.Accounts.Items.Single().Remembered, "logout invalidates idle formats");
        Click(add);
        input.Password = AccountChecks.Dummy;
        Click(confirm);
        await Settle();
        Click(signOut);
        await Settle();
        Capture(window, snapshots, "accounts-signout");
        Click(confirm);
        Assert.True(window.Accounts.Items.Count == 0 && !Directory.EnumerateFiles(store.AccountDirectory, "*.bin").Any(),
            "sign out clears both in-memory and remembered accounts");
        string logs = string.Join('\n', window.Session.Snapshot().Lines.Concat(window.Session.Since(0).Select(x => x.Line)));
        Assert.True(!logs.Contains(AccountChecks.Dummy) && !logs.Contains(active.Number) && !logs.Contains(address),
            "direct authorization kept out of both diagnostic feeds");
        window.Close();
        await Until(() => !window.IsVisible, "close direct session window");
        Assert.Passed("WPF quick direct login, busy guard, timeout invalidation, bulk confirmation, persisted removal and log privacy");
    }

    public static async Task RecordAsync(string root, string tools, string parser, string? snapshots)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "本机授权录制")).FullName;
        var store = new PreferenceStore(Path.Combine(root, "授权录制设置", "prefs.json"));
        Assert.True(store.TrySave(new(folder, 0), out _), "test output path");
        var probe = new YtDlpProbe(parser);
        var window = CreateWindow(store, probe, new Recorder(probe, tools));
        var view = Find<TaskView>(window, "TaskPage");
        var accounts = Find<AccountView>(window, "AccountPage");
        var listing = Find<ItemsControl>(accounts, "AccountList");
        var panel = Find<RecordingPanel>(window, "RecordPanel");
        var confirm = Find<Button>(window, "ConfirmButton");
        var choose = Find<ComboBox>(window, "AccountBox");
        var show = Find<RadioButton>(window, "ShowAccounts");
        show.IsChecked = true;
        await Settle();
        Click(Find<Button>(accounts, "SampleAccountButton"));
        Find<CheckBox>(window, "RememberAccount").IsChecked = true;
        Click(confirm);
        Assert.True(window.Accounts.Items.Count == 1, "Create remembered sample: " + Find<TextBlock>(window, "Validation").Text);
        var account = window.Accounts.Items.Single();
        string value = account.Read()!.SampleValue;
        Find<RadioButton>(window, "ShowTasks").IsChecked = true;
        window.Width = 1444;
        window.Height = 852;
        await Settle();
        Click(Find<Button>(view, "AddButton"));
        choose.SelectedIndex = 1;
        await Settle();
        Capture(window, snapshots, "accounts-signal-175", 1.75);
        Click(Find<Button>(window, "SignalButton"));
        await Until(() => window.Board.AllCount == 1, "test account added a signal");
        await window.Board.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(55));
        var card = window.Board.Cards.Single();
        Assert.True(card.Input?.Account == account && card.CanRecord, card.Message);
        await Settle();
        Click(ActionButton(view, card, "RecordButton"));
        await RequireStartAsync(panel, confirm, "account-bound preflight");
        Find<RadioButton>(panel, "Beginning").IsChecked = true;
        Find<RadioButton>(panel, "Timed").IsChecked = true;
        Find<TextBox>(panel, "Minutes").Text = "0";
        Find<TextBox>(panel, "Seconds").Text = "4";
        Click(confirm);
        Assert.True(card.IsRecording, "started authorized recording");
        await Settle();
        CheckSpacing(view, card, "RecordingProgress");
        Capture(window, snapshots, "progress-recording-175", 1.75);
        window.Width = 840;
        window.Height = 520;
        await Settle();
        CheckSpacing(view, card, "RecordingProgress");
        Capture(window, snapshots, "progress-recording-compact");
        show.IsChecked = true;
        await Settle();
        var remove = ActionButton(listing, listing.Items[0], "RemoveAccountButton");
        Click(remove);
        Assert.True(!confirm.IsVisible && account.Available, "recording prevents account removal");
        await window.Recordings.Completion.WaitAsync(TimeSpan.FromSeconds(60));
        var result = window.Recordings.Entries.Single().Result;
        Assert.True(result.Playable && result.Duration.TotalSeconds is > 3.5 and < 4.5, result.Message);
        string history = string.Join('\n', Directory.EnumerateFiles(store.HistoryDirectory).Select(File.ReadAllText));
        foreach (var privateValue in new[] { account.Number, value, card.Input!.Key, "LD_Test", ".m3u8", "127.0.0.1" })
            Assert.True(!history.Contains(privateValue), "private account information in recording history");
        Click(remove);
        Click(confirm);
        Assert.True(!card.CanRecord && !card.HasFormats && card.State == ProbeState.LoginRequired,
            "removal clears all ready formats");
        Assert.True(File.Exists(result.FilePath), "saved recording preserved on removal");
        window.Close();
        await Until(() => !window.IsVisible, "account recording window exits");
        Assert.True(!Directory.EnumerateFiles(store.AccountDirectory, "*", SearchOption.AllDirectories).Any(),
            "no authorization data left after removal");
        Assert.Passed("WPF selected account to real yt-dlp, preflight, timed media, history privacy, removal, files retained");
    }
}
