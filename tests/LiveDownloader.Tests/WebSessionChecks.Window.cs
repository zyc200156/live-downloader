using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using Microsoft.Web.WebView2.Core;
using static LiveDownloader.Tests.WindowChecks;
using static LiveDownloader.Tests.RecordingWindowChecks;

namespace LiveDownloader.Tests;

internal static partial class WebSessionChecks
{
    private static async Task BrowserAsync(string root, string? snapshots, string? tools)
    {
        // Recorder holds the shared parser update lock. An inert file can be locked but cannot run.
        string lease = Path.Combine(root, "web-parser-lock.txt");
        File.WriteAllText(lease, "test lock");
        var probe = new YtDlpProbe(lease, TimeSpan.FromSeconds(12));
        var window = CreateWindow(new PreferenceStore(Path.Combine(root, "browser", "prefs.json")), probe);
        var page = Find<AccountView>(window, "AccountPage");
        var open = Find<Button>(page, "WebLoginButton");
        Find<RadioButton>(window, "ShowAccounts").IsChecked = true;
        await Settle();
        CaptureElement(page, snapshots, "web-account-entry", 1, (Brush)window.FindResource("Canvas"));
        window.Width = 840;
        window.Height = 520;
        await Settle();
        Assert.True(open.IsVisible && open.ActualWidth > 85, "compact web entry available");
        CaptureElement(page, snapshots, "web-compact", 1, (Brush)window.FindResource("Canvas"));
        window.Width = 1160;
        window.Height = 750;
        await Settle();
        var missing = new WebLoginWindow(Path.Combine(root, "no-runtime"), null)
        {
            Owner = window, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -25000, Top = -25000,
            CreateEnvironment = _ => throw new WebView2RuntimeNotFoundException()
        };
        missing.Show();
        await Settle();
        Click(Find<Button>(missing, "BiliButton"));
        await Settle();
        Assert.True(!missing.Accepted && Find<TextBlock>(missing, "Intro").Text.Contains("WebView2") &&
            Find<TextBlock>(missing, "Intro").Text.Contains("导入账号") && Find<Button>(missing, "CancelChooser").IsEnabled,
            "missing runtime leaves a usable fallback");
        Click(Find<Button>(missing, "CancelChooser"));
        Assert.True(Find<Button>(page, "ImportAccountButton").IsEnabled && window.Accounts.Items.Count == 0,
            "no profile on runtime failure");
        Assert.Passed("missing WebView2 leaves account import available with no new profile");
        bool cancel = true;
        Exception? problem = null;
        var exit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var profileNames = new HashSet<string>();
        int documents = 0;
        var site = AccountSite.Bilibili;
        int status = 200;
        window.CreateWebWindow = (folder, previous) =>
        {
            var dialog = new WebLoginWindow(folder, previous)
            {
                WindowStyle = WindowStyle.None, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -25000, Top = -25000
            };
            dialog.BrowserReady += web =>
            {
                web.Environment.BrowserProcessExited += (_, _) => exit.TrySetResult();
                Assert.True(web.Profile.IsInPrivateModeEnabled && profileNames.Add(web.Profile.ProfileName) &&
                    !web.Settings.AreHostObjectsAllowed && !web.Settings.IsWebMessageEnabled &&
                    !web.Settings.IsPasswordAutosaveEnabled && !web.Settings.IsGeneralAutofillEnabled, "isolated login profile");
                web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                    CoreWebView2WebResourceRequestSourceKinds.All);
                web.WebResourceRequested += (_, e) =>
                {
                    // No external login, credentials, network or real stream is involved.
                    string body = "<!doctype html><html><body>本机网页登录测试</body></html>";
                    int code = 200;
                    if (e.Request.Uri == Room || e.Request.Uri == Douyin)
                    {
                        documents++;
                        code = status;
                        body = e.Request.Uri == Room ? BiliPage() : DouyinChecks.Page();
                    }
                    e.Response = web.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),
                        code, code == 200 ? "OK" : "Forbidden", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\n");
                };
            };
            dialog.ContentRendered += async (_, _) =>
            {
                try
                {
                    await Settle();
                    if (cancel)
                    {
                        CaptureElement(Find<Grid>(dialog, "Choose"), snapshots, "web-login-choices", 1.25,
                            (Brush)window.FindResource("Canvas"));
                        Click(Find<Button>(dialog, "CancelChooser"));
                        return;
                    }
                    var select = Find<Button>(dialog, site == AccountSite.Bilibili ? "BiliButton" : "DouyinButton");
                    var accept = Find<Button>(dialog, "AcceptButton");
                    Click(select);
                    await Until(() => accept.IsEnabled || select.IsVisible && select.IsEnabled, "local WebView2 login");
                    Assert.True(accept.IsEnabled, "initialization " + Find<TextBlock>(dialog, "Intro").Text);
                    Click(accept);
                }
                catch (Exception e) { problem = e; dialog.Dispose(); }
            };
            return dialog;
        };
        try
        {
            Click(open);
            if (problem != null) throw problem;
            Assert.True(window.Accounts.Items.Count == 0, "cancel adds no account");
            cancel = false;
            Click(open);
            if (problem != null) throw problem;
            var first = window.Accounts.Items.Single();
            var input = Link(Room).WithAccount(first);
            var info = await probe.InspectCardAsync(input, default, default);
            Assert.True(first.IsWeb && info.State == ProbeState.Live && info.Preview?.Title == Title && documents == 1,
                $"private Bilibili browser round trip {info.State} ({documents})");
            site = AccountSite.Douyin;
            Find<RadioButton>(window, "ShowTasks").IsChecked = true;
            await Settle();
            Click(Find<Button>(Find<TaskView>(window, "TaskPage"), "AddButton"));
            var linkBox = Find<TextBox>(window, "LinkBox");
            linkBox.Text = Douyin;
            await Settle();
            Click(Find<Button>(window, "QuickWeb"));
            if (problem != null) throw problem;
            Assert.True(Find<ComboBox>(window, "AccountBox").SelectedIndex == 2 && linkBox.Text == Douyin,
                "editor keeps the room and selects the new web account");
            Click(Find<Button>(window, "CancelButton"));
            var second = window.Accounts.Items.Last();
            var dy = Link(Douyin).WithAccount(second);
            var parallel = await Task.WhenAll(probe.InspectAsync(input, default), probe.InspectAsync(dy, default),
                probe.InspectAsync(input, default));
            Assert.True(profileNames.Count == 2 && parallel.All(i => i.State == ProbeState.Live) &&
                parallel[1].Preview?.Title == "自制音画" && documents == 4, $"separate live profiles {profileNames.Count}, {documents} documents, states {string.Join(",", parallel.Select(i => i.State))}");
            status = 403;
            Assert.True((await probe.InspectAsync(dy, default)).State == ProbeState.LoginRequired && documents == 5,
                "browser denial does not try a different route");
            status = 200;
            if (tools != null)
                await RecordAsync(Path.Combine(root, "web-media"), tools, probe, input, dy, window.Accounts);
            window.Accounts.Remove(second);
            Assert.True(second.Revoked && first.Available, "independent browser disposal");
            Assert.Passed("WPF WebView2 local website login, cancellation, two InPrivate sessions, serialized refresh and 403");
        }
        finally
        {
            window.Close();
            await Until(() => !window.IsVisible, "close browser test window");
            if (profileNames.Count > 0) await exit.Task.WaitAsync(TimeSpan.FromSeconds(14));
        }
    }
}
