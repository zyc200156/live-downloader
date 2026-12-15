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
        string? importButton = null;
        var fixtures = new Dictionary<AccountSite, Website>
        {
            [AccountSite.HuyaWeb] = new(),
            [AccountSite.DouyuWeb] = new(),
            [AccountSite.KuaishouWeb] = new(),
            [AccountSite.TwitCastingWeb] = new()
        };
        Exception? problem = null;
        var exit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var profileNames = new HashSet<string>();
        int documents = 0;
        var site = AccountSite.Bilibili;
        int status = 200, checks = 0, players = 0, playerStatus = 200;
        bool signedIn = false;
        string browserAgent = "";
        string playerUri = BilibiliWebRoom.Player(new Uri(Room), Encoding.UTF8.GetBytes(BiliPage()))!.AbsoluteUri;
        window.CreateWebWindow = (folder, previous) =>
        {
            var dialog = new WebLoginWindow(folder, previous)
            {
                WindowStyle = WindowStyle.None, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -25000, Top = -25000
            };
            CoreWebView2? controller = null;
            dialog.BrowserReady += web =>
            {
                controller = web;
                if (dialog.Site == AccountSite.Bilibili) browserAgent = web.Settings.UserAgent;
                web.Environment.BrowserProcessExited += (_, _) => exit.TrySetResult();
                Assert.True(web.Profile.IsInPrivateModeEnabled && profileNames.Add(web.Profile.ProfileName) &&
                    !web.Settings.AreHostObjectsAllowed && !web.Settings.IsWebMessageEnabled &&
                    !web.Settings.IsPasswordAutosaveEnabled && !web.Settings.IsGeneralAutofillEnabled, "isolated login profile");
                web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                    CoreWebView2WebResourceRequestSourceKinds.All);
                web.WebResourceRequested += (_, e) =>
                {
                    if (e.Response != null) return;
                    // No external login, credentials, network or real stream is involved.
                    string body = "<!doctype html><html><body>本机网页登录测试</body></html>";
                    int code = 200;
                    string headers = "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\n";
                    if (fixtures.TryGetValue(dialog.Site, out var website))
                    {
                        website.Respond(dialog.Site, e.Request.Uri, ref body, ref headers);
                        if (WebRooms.ChannelMedia(dialog.Site, new Uri(e.Request.Uri)))
                            code = website.Denied ? 403 : website.Limited ? 429 : 200;
                    }
                    else if (e.Request.Uri == "https://api.bilibili.com/x/web-interface/nav" || e.Request.Uri == playerUri)
                    {
                        headers = "Content-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\n" +
                            "Access-Control-Allow-Origin: https://live.bilibili.com\r\nAccess-Control-Allow-Credentials: true\r\n";
                        if (e.Request.Uri == playerUri)
                        {
                            players++;
                            code = playerStatus;
                            body = BiliPlayer();
                        }
                        else
                        {
                            checks++;
                            body = signedIn ? """{"code":0,"data":{"isLogin":true,"name":"private-test-account"}}"""
                                : """{"code":-101,"data":{"isLogin":false}}""";
                        }
                    }
                    else if (e.Request.Uri == Room || e.Request.Uri == Douyin)
                    {
                        documents++;
                        code = status;
                        body = e.Request.Uri == Room ? BiliPage() : DouyinChecks.Page();
                    }
                    e.Response = web.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),
                        code, code == 200 ? "OK" : code == 429 ? "Too Many Requests" : "Forbidden", headers);
                };
            };
            dialog.ContentRendered += async (_, _) =>
            {
                try
                {
                    await Settle();
                    if (importButton != null)
                    {
                        if (importButton == "suggested")
                        {
                            await SelectTargetAsync(dialog, snapshots);
                            Click(Find<Button>(dialog, "FileButton"));
                            return;
                        }
                        Click(Find<Button>(dialog, importButton));
                        return;
                    }
                    if (cancel)
                    {
                        var box = Find<ComboBox>(dialog, "TargetBox");
                        var names = box.Items.OfType<LoginTarget>().ToList();
                        Assert.True(box.SelectedIndex == 0 && box.IsVisible && names.Count == 11 &&
                            names.DistinctBy(x => x.Domain).Count() == names.Count &&
                            names.Count(x => x.Web != null) == 6 && names.All(x => x.Label != x.Domain) &&
                            Find<TextBlock>(dialog, "SuggestedBy").Text == "常用网站", "public list before a room is added");
                        CaptureElement(Find<Grid>(dialog, "Choose"), snapshots, "web-login-choices", 1.25,
                            (Brush)window.FindResource("Canvas"));
                        box.SelectedItem = names.Single(x => x.Domain == "huya.com");
                        await Settle();
                        Assert.True(Find<Button>(dialog, "HuyaButton").IsVisible &&
                            !Find<Button>(dialog, "BiliButton").IsVisible && Find<Button>(dialog, "FileButton").IsVisible,
                            "common website narrows down both methods");
                        box.SelectedItem = LoginTarget.YouTube;
                        await Settle();
                        Assert.True(!Find<Button>(dialog, "HuyaButton").IsVisible && Find<Button>(dialog, "FileButton").IsVisible &&
                            Find<TextBlock>(dialog, "FileDescription").Text.Contains("youtube.com"),
                            "file-only selection before adding a room");
                        CaptureElement(Find<Grid>(dialog, "Choose"), snapshots, "website-file-only", 1.25,
                            (Brush)window.FindResource("Canvas"));
                        Click(Find<Button>(dialog, "CancelChooser"));
                        return;
                    }
                    var select = Find<Button>(dialog, site switch
                    {
                        AccountSite.Bilibili => "BiliButton", AccountSite.Douyin => "DouyinButton",
                        AccountSite.HuyaWeb => "HuyaButton", AccountSite.DouyuWeb => "DouyuButton",
                        AccountSite.KuaishouWeb => "KuaishouButton", _ => "TwitCastingButton"
                    });
                    if (site == AccountSite.Douyin)
                        Assert.True(Find<ComboBox>(dialog, "TargetBox").SelectedItem is LoginTarget { Web: AccountSite.Douyin } &&
                            !Find<Button>(dialog, "BiliButton").IsVisible, "the editor suggests just the valid room site");
                    var accept = Find<Button>(dialog, "AcceptButton");
                    Click(select);
                    await Until(() => accept.IsEnabled || select.IsVisible && select.IsEnabled, "local WebView2 login");
                    Assert.True(accept.IsEnabled, "initialization " + Find<TextBlock>(dialog, "Intro").Text);
                    if (fixtures.TryGetValue(site, out var website))
                        await LoginSiteAsync(dialog, controller!, website);
                    if (site == AccountSite.Bilibili)
                    {
                        Assert.True(controller?.Source == "https://live.bilibili.com/", "start inside the live website");
                        Click(accept);
                        await Until(() => accept.IsEnabled || dialog.Accepted, "anonymous login response");
                        Assert.True(!dialog.Accepted && checks == 1 &&
                            Find<TextBlock>(dialog, "Status").Text.Contains("尚未登录") && controller!.Settings.IsScriptEnabled,
                            $"anonymous page must not be accepted ({checks}, {Find<TextBlock>(dialog, "Status").Text})");
                        controller!.Navigate("https://passport.bilibili.com/login");
                        await Until(() => accept.IsEnabled && Find<TextBlock>(dialog, "Origin").Text == "https://passport.bilibili.com",
                            "passport transition");
                        signedIn = true;
                        controller.Navigate("https://www.bilibili.com/");
                        await Until(() => accept.IsEnabled && Find<TextBlock>(dialog, "Origin").Text == "https://www.bilibili.com",
                            "post-login transition");
                        controller.Navigate("https://untrusted.example/");
                        await Until(() => Find<TextBlock>(dialog, "Status").Text.Contains("已拦截"), "external redirect rejected");
                        Assert.True(accept.IsEnabled && controller.Source == "https://www.bilibili.com/",
                            "blocking an external redirect must not strand the completed login");
                    }
                    Click(accept);
                    await Until(() => dialog.Accepted || accept.IsEnabled || !dialog.IsVisible, "confirm website session");
                    Assert.True(dialog.Accepted, "confirmation failed " + Find<TextBlock>(dialog, "Status").Text);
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
            await CheckImportsAsync(window, root, snapshots, button =>
            {
                importButton = button;
                Click(open);
                importButton = null;
                if (problem != null) throw problem;
            });
            Click(open);
            if (problem != null) throw problem;
            var first = window.Accounts.Items.Single();
            var input = Link(Room).WithAccount(first);
            var info = await probe.InspectCardAsync(input, default, default);
            Assert.True(first.IsWeb && info.State == ProbeState.Live && info.Preview?.Title == Title && documents == 1,
                $"private Bilibili browser round trip {info.State} ({documents})");
            Assert.True(first.WebSignIn == WebSignIn.Confirmed && checks == 3 && players == 1 &&
                info.Formats?.First().Quality == "原画" && info.Formats.Any(f => f.Quality == "超清") &&
                !info.ToString().Contains("private-test-account"), "confirmed live player adds the permitted quality");
            Assert.True(!string.IsNullOrEmpty(browserAgent) && info.Formats!.All(f =>
                f.Sources!.Video.UserAgent == browserAgent && f.Sources.Video.BilibiliPage?.AbsoluteUri == Room),
                "browser and its fresh tracks have the same runtime identifier");
            await CheckBiliDenialAsync(input, info, browserAgent);
            foreach (var invalid in new[] { "", "custom", " " + browserAgent, browserAgent + " extra", browserAgent + "\r\nHeader: value" })
                Assert.True(WebRooms.WebViewAgent(invalid) == null, "unexpected or extended agents are never relayed");
            Assert.Passed("Bilibili anonymous refusal, same-profile passport return, status check and original quality");
            site = AccountSite.Douyin;
            Find<RadioButton>(window, "ShowTasks").IsChecked = true;
            await Settle();
            Click(Find<Button>(Find<TaskView>(window, "TaskPage"), "AddButton"));
            var linkBox = Find<TextBox>(window, "LinkBox");
            await CheckTargetAsync(window, linkBox, () =>
            {
                importButton = "suggested";
                Click(Find<Button>(window, "QuickWeb"));
                importButton = null;
                if (problem != null) throw problem;
            });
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
            Find<RadioButton>(window, "ShowAccounts").IsChecked = true;
            await Settle();
            async Task<LinkInput> AddSite(AccountSite platform, string url)
            {
                site = platform;
                Click(open);
                if (problem != null) throw problem;
                var task = Link(url + "?ref=discard#demo").WithAccount(window.Accounts.Items.Last());
                if (platform is AccountSite.HuyaWeb or AccountSite.DouyuWeb)
                    await CheckChannelAsync(probe, task, fixtures[platform]);
                else await CheckSiteAsync(probe, fixtures[platform], task, platform == AccountSite.KuaishouWeb);
                return task;
            }
            var ks = await AddSite(AccountSite.KuaishouWeb, Ks);
            var tc = await AddSite(AccountSite.TwitCastingWeb, Tc);
            var hy = await AddSite(AccountSite.HuyaWeb, Huya);
            var douyu = await AddSite(AccountSite.DouyuWeb, Douyu);
            Assert.True(profileNames.Count == 6, "six independent website profiles");
            window.Height = 840;
            await Settle();
            CaptureElement(page, snapshots, "web-login-status", 1, (Brush)window.FindResource("Canvas"));
            if (tools != null)
                await RecordAsync(Path.Combine(root, "web-media"), tools, probe, input, dy, ks, tc, hy, douyu, window.Accounts, browserAgent);
            foreach (var task in new[] { ks, tc, hy, douyu })
            {
                var fixture = fixtures[task.Account!.Site];
                int count = fixture.Players;
                fixture.SignedIn = false;
                var expired = await probe.InspectCardAsync(task, default, default);
                Assert.True(expired.State == ProbeState.LoginRequired && !task.Account.Available &&
                    expired.Preview == null && expired.Formats == null && count == fixture.Players, "no guest request after loss");
            }
            playerStatus = 403;
            Assert.True((await probe.InspectAsync(input, default)).State == ProbeState.LoginRequired &&
                first.Available, "no anonymous page fallback after player refusal");
            window.Accounts.Remove(second);
            Assert.True(second.Revoked && first.Available, "independent browser disposal");
            signedIn = false;
            int beforeLoss = players;
            var lost = await probe.InspectCardAsync(input, default, default);
            Assert.True(lost.State == ProbeState.LoginRequired && lost.Preview == null && lost.Formats == null &&
                first.WebSignIn == WebSignIn.SignedOut && !first.Available && input.AuthorizationError?.Contains("重新登录") == true &&
                players == beforeLoss, "login loss prevents another playback request");
            Assert.Passed("Bilibili player denial and login loss leave no anonymous formats or preview");
            Assert.Passed("WPF WebView2 local website login, cancellation, six InPrivate sessions, serialized refresh and 403");
        }
        finally
        {
            window.Close();
            await Until(() => !window.IsVisible, "close browser test window");
            if (profileNames.Count > 0) await exit.Task.WaitAsync(TimeSpan.FromSeconds(14));
        }
    }
}
