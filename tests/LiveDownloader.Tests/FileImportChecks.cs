using System.Text;
using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static class FileImportChecks
{
    private const string Header = AccountChecks.FileHeader;
    private const string Row = ".bilibili.com\tTRUE\t/\tTRUE\t0\tLD_DEMO\tdemo-only\n";

    private static string Sample()
    {
        using var file = typeof(FileImportChecks).Assembly.GetManifestResourceStream("bilibili-demo.txt")!;
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private static void Reject(Action action, string expected)
    {
        try { action(); }
        catch (InvalidDataException error)
        {
            Assert.True(error.Message.Contains(expected) && !error.Message.Contains("demo-only") &&
                !error.Message.Contains("LD_") && !error.Message.Contains("bilibili.com") &&
                !error.Message.Contains("private-source"), "safe, specific import error " + expected);
            return;
        }
        throw new InvalidOperationException("expected rejection " + expected);
    }

    public static void Run(string root)
    {
        string sample = Sample();
        string file = Path.Combine(root, "private-source-83.TXT");
        File.WriteAllText(file, sample.ReplaceLineEndings("\r\n"), new UTF8Encoding(true));
        var preview = AccountImport.FromFile(file);
        Assert.True(preview.Site == AccountSite.Bilibili && preview.Review is
            { Format: "Netscape TXT", Accepted: 1, Repeated: 1, Inactive: 1, Incompatible: 1,
                FirstIncompatibleLine: 8, RequiresConfirmation: true }, "documented synthetic fixture with BOM and CRLF");
        string folder = Path.Combine(root, "复核 TXT");
        using var store = new AccountStore(folder, new WindowsAccountProtection());
        Reject(() => store.Import(preview, true), "只导入兼容记录");
        Reject(() => store.Import(AccountSite.Bilibili, file, false), "只导入兼容记录");
        Assert.True(!Directory.Exists(folder) && store.Items.Count == 0, "no write before consent");
        var saved = store.Import(preview, true, acceptPartial: true);
        Reject(() => store.Import(preview, false, saved), "只导入兼容记录");
        Assert.True(saved.Available && saved.Remembered && !saved.Revoked, "reject before replacing remembered account");
        store.Load();
        var jar = store.Items.Single().Read()!;
        Assert.Equal(Header + Row, Encoding.UTF8.GetString(jar.Export(true)), "persist only reviewed entries");
        Assert.True(File.ReadAllText(file).ReplaceLineEndings("\n") == sample, "original is preserved");
        store.Remove(store.Items.Single());
        Assert.Passed("Netscape public fixture, physical line numbers, explicit partial consent, rotation and encrypted reload");

        foreach (var (host, site) in new[] { ("bilibili.com", AccountSite.Bilibili),
            ("youtube.com", AccountSite.YouTube), ("douyin.com", AccountSite.Douyin) })
        {
            string row = Row.Replace("bilibili.com", host.ToUpperInvariant());
            var detected = AccountImport.FromText("\n" + Header + "\n# comment\n#HttpOnly_" + row + row);
            Assert.True(detected.Site == site && detected.Review is { Accepted: 1, Repeated: 1, RequiresConfirmation: false },
                "single-site, comments and duplicate");
        }
        const string local = "live.bilibili.com\tFALSE\t/room\tFALSE\t4102444800.55\tLD_LOCAL\tkept\n";
        var scope = AccountImport.FromText(Header + local + Row.Replace("demo-only", "") +
            Row.Replace("\t0\t", "\t0.2\t") + Row.Replace("demo-only", "偏好"));
        Assert.True(scope.Review is { Accepted: 1, Incompatible: 1, Inactive: 2, FirstIncompatibleLine: 5 },
            "empty, fractional epoch and unsupported Unicode");
        store.Import(scope, true, acceptPartial: true);
        store.Load();
        var scoped = store.Items.Single().Read()!;
        var room = new Uri("https://live.bilibili.com/room/1");
        Assert.True(scoped.ForRequest(room, room) == "LD_LOCAL=kept" && scoped.LastExpiry == 4102444800,
            "scoped fractional expiry");
        foreach (string url in new[] { "http://live.bilibili.com/room", "https://live.bilibili.com/room2",
            "https://api.live.bilibili.com/room", "https://www.youtube.com/room" })
            Assert.True(scoped.ForRequest(room, new Uri(url)) == null, "no scope widening");
        store.Remove(store.Items.Single());
        Assert.Passed("three platforms, HttpOnly, blank and expired rows, fractional expiry and HTTPS host/path scope");

        void RejectText(string text, string code) => Reject(() => AccountImport.FromText(text), code);
        RejectText("LD_DEMO=demo-only;", "TXT-01");
        RejectText(Header + new string('x', 8193), "TXT-02");
        RejectText(Header + "\r\n# comment\r\nLD_DEMO\tdemo-only", "TXT-03 · 第 4 行");
        RejectText(Header + Row.Replace("\tTRUE", "\t?", StringComparison.Ordinal), "TXT-04");
        foreach (string invalid in new[] { "-1", ".5", "1.", "1e2", "1.2.3", "253402300800", "253402300799.1" })
            RejectText(Header + Row.Replace("\t0\t", "\t" + invalid + "\t"), "TXT-05");
        RejectText(Header + Row.Replace("bilibili.com", "bilibili.com.example"), "TXT-06");
        foreach (string other in new[] { Row, Row.Replace("demo-only", ""), Row.Replace("\t0\t", "\t1\t"),
            Row.Replace("demo-only", "unsupported value") })
            RejectText(sample + other.Replace("bilibili.com", "youtube.com"), "TXT-07");
        string max = string.Concat(Enumerable.Repeat(Row, 256));
        Assert.True(AccountImport.FromText(Header + max).Review?.Repeated == 255, "exact row limit");
        RejectText(Header + max + Row, "TXT-08");
        RejectText(Header + Row.Replace("LD_DEMO", "__Host-LD_DEMO"), "TXT-09");
        foreach (string suffix in new[] { ";other", "\u0000", "\u007f", new string('x', 4097) })
            RejectText(Header + Row.Replace("demo-only", "demo-only" + suffix), "TXT-10");
        RejectText(Header + Row + Row.Replace("demo-only", "other"), "TXT-11");
        RejectText(Header + Row + Row.Replace("\tTRUE\t/", "\tFALSE\t/"), "TXT-11");
        RejectText(Header + Row.Replace("demo-only", "bad,value"), "TXT-12");
        RejectText(Header + "# no rows\n", "TXT-13");
        RejectText(Header + Row.Replace("demo-only", ""), "FILE-04");
        RejectText(AccountChecks.JsonFile.Replace("only-here", "bad,value"), "无法识别");
        Reject(() => SiteCookies.Parse(AccountSite.Bilibili, Encoding.UTF8.GetBytes(sample)), "TXT-11");
        File.WriteAllBytes(file, [0xff, 0xfe, 0xfa]);
        Reject(() => AccountImport.FromFile(file), "FILE-02");
        File.WriteAllBytes(file, new byte[SiteCookies.MaxBytes + 1]);
        Reject(() => AccountImport.FromFile(file), "FILE-01");
        Assert.Passed("private TXT diagnostics, header vs Netscape, mixed-site inactive rows, size limits and strict JSON");
    }

    public static async Task CheckWindowAsync(string root, string? snapshots)
    {
        var settings = new PreferenceStore(Path.Combine(root, "文件复核界面", "prefs.json"));
        string file = Path.Combine(root, "private-source-display.txt");
        File.WriteAllText(file, Sample());
        var window = CreateWindow(settings, new FakeProbe((_, _) => throw new InvalidOperationException("offline only")));
        var page = Find<AccountView>(window, "AccountPage");
        var pick = Find<Button>(page, "QuickFileButton");
        var confirm = Find<Button>(window, "ConfirmButton");
        var cancel = Find<Button>(window, "CancelButton");
        var warning = Find<TextBlock>(window, "PartialReason");
        var agree = Find<CheckBox>(window, "AcceptPartial");
        var remember = Find<CheckBox>(window, "RememberAccount");
        var stats = Find<TextBlock>(window, "PlatformHint");
        var error = Find<TextBlock>(window, "Validation");
        var paste = Find<Button>(window, "PasteAccountButton");
        window.Width = 840;
        window.Height = 520;
        Find<RadioButton>(window, "ShowAccounts").IsChecked = true;
        await Settle();
        window.PickAuthorization = _ => null;
        Click(pick);
        Assert.True(!confirm.IsVisible && window.Accounts.Items.Count == 0, "cancel quick chooser");
        window.PickAuthorization = _ => file;
        Click(pick);
        await Settle();
        Capture(window, snapshots, "accounts-review-small");
        Assert.True(agree.IsVisible && agree.IsChecked == false && warning.Text.Contains("第 8 行") &&
            stats.Text.Contains("可导入 1 条") && stats.Text.Contains("重复 1 条") && stats.Text.Contains("过期或空值 1 条") &&
            remember.IsChecked == false && !stats.Text.Contains("private-source"), $"sanitized file review before confirmation. Visible={agree.IsVisible} Count={stats.Text.Length} Alert={error.IsVisible} Pending={window.PendingSince.HasValue}");
        Assert.True(Find<ScrollViewer>(window, "DialogBody").ScrollableHeight == 0, "review fits the minimum window");
        var guide = Find<Button>(window, "FileGuideButton");
        Click(guide);
        await Settle();
        Assert.True(Find<Border>(window, "ImportGuide").IsVisible, "file format help");
        Click(guide);
        Assert.True(!confirm.IsEnabled && window.Accounts.Items.Count == 0 &&
            Equals(agree.Content, "同意跳过 1 条，只导入 1 条兼容记录") &&
            Find<TextBlock>(window, "ShortcutHint").Text.Contains("请先勾选"), "explicit partial consent required");
        agree.IsChecked = true;
        Assert.True(confirm.IsEnabled && !error.IsVisible, "acknowledgement enables confirmation");
        agree.IsChecked = false;
        Assert.True(!confirm.IsEnabled, "revoking consent disables confirmation again");
        agree.IsChecked = remember.IsChecked = true;
        window.DropAuthorization([file]);
        Assert.True(!confirm.IsEnabled && agree.IsChecked == false && remember.IsChecked == false, "no inherited consent on drop");
        agree.IsChecked = remember.IsChecked = true;
        window.PickAuthorization = _ => null;
        Click(Find<Button>(window, "AccountFileButton"));
        Assert.True(!agree.IsVisible && remember.IsChecked == false && window.PendingSince == null,
            "cancelling the new picker clears the previous selection");
        window.PickAuthorization = _ => file;
        window.DropAuthorization([file]);
        agree.IsChecked = remember.IsChecked = true;
        window.ReadAuthorizationText = () => "LD_DEMO=demo-only;";
        Click(paste);
        Assert.True(!agree.IsVisible && error.Text.Contains("TXT-01") && !error.Text.Contains("demo-only") &&
            remember.IsChecked == false && window.PendingSince == null, "invalid input discards pending authorization");
        await Settle();
        Capture(window, snapshots, "accounts-header-error");
        Click(confirm);
        Assert.True(window.Accounts.Items.Count == 0, "no stale preview reuse");
        window.DropAuthorization([file]);
        agree.IsChecked = remember.IsChecked = true;
        window.PendingSince = Environment.TickCount64 - 6 * 60_000L;
        window.CheckSessionTimeouts();
        Assert.True(error.Text.Contains("5 分钟") && !agree.IsVisible && remember.IsChecked == false, "timeout clears consent");
        Click(cancel);
        window.Width = 1160;
        window.Height = 750;
        // Same counts and line number as the report. All names and values are synthetic.
        window.ReadAuthorizationText = () => Header +
            string.Concat(Enumerable.Range(1, 26).Select(n => Row.Replace("LD_DEMO", $"LD_{n}"))) +
            Row.Replace("demo-only", "quoted,preference");
        Click(pick);
        Click(paste);
        await Settle();
        Assert.True(!confirm.IsEnabled && warning.Text.Contains("第 28 行") &&
            Equals(agree.Content, "同意跳过 1 条，只导入 26 条兼容记录") && stats.Text.Contains("可导入 26 条") &&
            !warning.Text.Contains("preference") && remember.IsChecked == false, "review 26 usable rows and one incompatible row");
        Capture(window, snapshots, "accounts-26-items", 1.75);
        agree.IsChecked = true;
        Click(confirm);
        Assert.True(window.Accounts.Items.Single() is { Remembered: false } &&
            Find<TextBlock>(window, "ToastText").Text.Contains("已导入 26 条，跳过 1 条"), "summary after explicit import");
        window.Accounts.Remove(window.Accounts.Items.Single());
        Assert.Passed("WPF real-world TXT counts, disabled confirmation until opt-in, reversal and subset receipt");
        Click(pick);
        await Settle();
        Capture(window, snapshots, "accounts-review");
        CaptureElement(Find<Border>(window, "DialogFrame"), snapshots, "authorization-preview", 1.5);
        agree.IsChecked = true;
        Click(cancel);
        Click(pick);
        Assert.True(agree.IsChecked == false && window.Accounts.Items.Count == 0, "cancel does not import or keep consent");
        agree.IsChecked = true;
        Click(confirm);
        Assert.True(window.Accounts.Items.Single() is { Remembered: false, Site: AccountSite.Bilibili } &&
            File.ReadAllText(file) == Sample(), "confirmed subset is session-only by default");
        string logs = string.Join('\n', window.Session.Snapshot().Lines.Concat(window.Session.Since(0).Select(x => x.Line)));
        foreach (string token in new[] { "private-source", "LD_", "demo-only", "bilibili.com" })
            Assert.True(!logs.Contains(token), "file import privacy");
        window.Close();
        await Until(() => !window.IsVisible, "close review window");
        Assert.Passed("WPF quick file choice, visible preview, explicit opt-in, cancellation, invalid replacement, timeout and privacy");
    }
}
