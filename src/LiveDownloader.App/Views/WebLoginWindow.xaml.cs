using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using LiveDownloader.Core.Accounts;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace LiveDownloader.App.Views;

public partial class WebLoginWindow : Window, IWebRoomSession
{
    private readonly string _folder;
    private readonly string _profile = "live-" + Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _lifetime = new();
    private WebView2? _view;
    private CoreWebView2? _core;
    private volatile bool _closed;
    private string _home = "";
    private bool _locked;
    private ulong? _loginNavigation;
    private string? _retry;
    private volatile WebSignIn _signIn;
    public WebSignIn SignIn => _signIn;
    internal bool Accepted { get; private set; }
    internal bool ImportRequested { get; private set; }
    internal LoginTarget? ImportTarget { get; private set; }
    public AccountSite Site { get; private set; }
    bool IWebRoomSession.Closed => _closed;
    internal event Action<CoreWebView2>? BrowserReady;
    internal Func<string, Task<CoreWebView2Environment>> CreateEnvironment { get; set; } =
        folder => CoreWebView2Environment.CreateAsync(null, folder);

    internal WebLoginWindow(string folder, AccountSite? previous)
    {
        InitializeComponent();
        _folder = Path.GetFullPath(folder);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        if (previous == null) return;
        ShowWebsite(previous);
        FileAlternatives.Visibility = Visibility.Collapsed;
        Intro.Text = "确认后将替换本机的网页会话。取消会保留原账号。";
        Height = MinHeight;
    }

    internal void Suggest(IReadOnlyList<LoginTarget> targets, bool editor)
    {
        bool fromLinks = targets.Count > 0;
        Suggestions.Visibility = Visibility.Visible;
        SuggestedBy.Text = !fromLinks ? "常用网站" : editor ? "已填链接中的网站" : "当前任务中的网站";
        TargetBox.Items.Add("全部网站");
        foreach (var target in fromLinks ? targets : LoginTarget.Common) TargetBox.Items.Add(target);
        TargetBox.SelectedIndex = editor && targets.Count == 1 ? 1 : 0;
    }

    private void ShowWebsite(AccountSite? site)
    {
        var active = site switch
        {
            AccountSite.Bilibili => BiliButton,
            AccountSite.Douyin => DouyinButton,
            AccountSite.HuyaWeb => HuyaButton,
            AccountSite.DouyuWeb => DouyuButton,
            AccountSite.KuaishouWeb => KuaishouButton,
            AccountSite.TwitCastingWeb => TwitCastingButton,
            null => null,
            _ => throw new ArgumentException("不支持该平台的网页登录。", nameof(site))
        };
        foreach (UIElement button in Sites.Children)
            button.Visibility = active == null || button == active ? Visibility.Visible : Visibility.Collapsed;
        Sites.Columns = active != null ? 1 : 2;
        Intro.Text = "网页会话闲置 30 分钟或关闭应用后退出。" + (site switch
        {
            null => "虎牙和斗鱼为扫码试用入口，仅核对网页当前播放的 FLV。",
            AccountSite.HuyaWeb or AccountSite.DouyuWeb => "扫码功能试用中，仅支持数字房间和网页当前播放的 FLV。",
            _ => ""
        });
    }

    private void ChangeTarget(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_closed || _view != null || !Suggestions.IsEnabled) return;
        var choice = TargetBox.SelectedItem as LoginTarget;
        bool fileOnly = choice is { Web: null };
        var area = SystemParameters.WorkArea;
        Height = Math.Min(area.Height, choice == null ? 682 : fileOnly ? MinHeight : 498);
        if (IsVisible && Top >= area.Top && Top < area.Bottom && Top + Height > area.Bottom)
            Top = Math.Max(area.Top, area.Bottom - Height);
        ShowWebsite(choice?.Web);
        Sites.Visibility = fileOnly ? Visibility.Collapsed : Visibility.Visible;
        Intro.Visibility = fileOnly ? Visibility.Collapsed : Visibility.Visible;
        YouTubeButton.Visibility = choice == null ? Visibility.Visible : Visibility.Collapsed;
        Imports.Columns = choice == null ? 2 : 1;
        FileButton.Content = choice == null ? "Firefox 等来源的文件" : $"导入 {choice.Label} 授权";
        FileDescription.Text = choice == null
            ? "YouTube 不支持在此窗口登录。可选择本人的单站点 TXT 或 JSON 文件，也可粘贴授权文本。"
            : (fileOnly ? "请使用已有授权。" : "") + $"仅接受 {choice.Domain} 的单站点 TXT 或 JSON。不会读取 Firefox 的登录数据。";
    }

    private void Import(object sender, RoutedEventArgs e)
    {
        if (!_closed && Sites.IsEnabled && FileAlternatives.IsVisible)
        {
            ImportRequested = true;
            ImportTarget = sender == YouTubeButton ? LoginTarget.YouTube : TargetBox.SelectedItem as LoginTarget;
            Close();
        }
    }

    private void Bili(object sender, RoutedEventArgs e) => Start(AccountSite.Bilibili);
    private void Douyin(object sender, RoutedEventArgs e) => Start(AccountSite.Douyin);
    private void Huya(object sender, RoutedEventArgs e) => Start(AccountSite.HuyaWeb);
    private void Douyu(object sender, RoutedEventArgs e) => Start(AccountSite.DouyuWeb);
    private void Kuaishou(object sender, RoutedEventArgs e) => Start(AccountSite.KuaishouWeb);
    private void TwitCasting(object sender, RoutedEventArgs e) => Start(AccountSite.TwitCastingWeb);
    private void Cancel(object sender, RoutedEventArgs e) => Close();

    private static bool Expected(Exception ex) => ex is WebView2RuntimeNotFoundException or COMException or
        InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or
        DllNotFoundException or NotSupportedException or TypeInitializationException or BadImageFormatException;

    private async void Start(AccountSite site)
    {
        if (_view != null || _closed || !Sites.IsEnabled) return;
        Site = site;
        Sites.IsEnabled = FileAlternatives.IsEnabled = Suggestions.IsEnabled = false;
        Intro.Text = "正在启动独立登录窗口…";
        (_home, SiteName.Text) = site switch
        {
            AccountSite.Bilibili => ("https://live.bilibili.com/", "哔哩哔哩"),
            AccountSite.Douyin => ("https://live.douyin.com/", "抖音"),
            AccountSite.HuyaWeb => ("https://www.huya.com/", "虎牙直播"),
            AccountSite.DouyuWeb => ("https://www.douyu.com/", "斗鱼直播"),
            AccountSite.KuaishouWeb => ("https://live.kuaishou.com/", "快手直播"),
            AccountSite.TwitCastingWeb => ("https://twitcasting.tv/", "TwitCasting"),
            _ => throw new InvalidOperationException()
        };
        AcceptButton.Content = site == AccountSite.Douyin ? "使用本次会话" : "确认登录并使用";
        try
        {
            var env = await CreateEnvironment(_folder);
            if (_closed) return;
            if (!Path.GetFullPath(env.UserDataFolder).Equals(_folder, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException();
            var options = env.CreateCoreWebView2ControllerOptions();
            options.ProfileName = _profile;
            options.IsInPrivateModeEnabled = true;
            _view = new WebView2 { AllowExternalDrop = false };
            BrowserHost.Content = _view;
            BrowserPanel.Visibility = Visibility.Visible;
            Choose.Visibility = Visibility.Collapsed;
            ReloadButton.IsEnabled = false;
            Status.Text = "正在准备独立网页…";
            await _view.EnsureCoreWebView2Async(env, options);
            if (_closed) return;
            var web = _view.CoreWebView2;
            if (!web.Profile.IsInPrivateModeEnabled || web.Profile.ProfileName != _profile)
                throw new InvalidOperationException();
            _core = web;
            Configure(web);
            BrowserReady?.Invoke(web);
            ReloadButton.IsEnabled = true;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(1110, area.Width * .93);
            Height = Math.Min(800, area.Height * .93);
            if (Owner != null)
            {
                Left = Owner.Left + (Owner.ActualWidth - Width) / 2;
                Top = Owner.Top + (Owner.ActualHeight - Height) / 2;
                if (Owner.IsActive || Owner.Left >= area.Left && Owner.Left < area.Right)
                {
                    Left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
                    Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
                }
            }
            Reload(this, new());
        }
        catch (Exception ex) when (Expected(ex))
        {
            if (_closed) return;
            ReleaseBrowser();
            BrowserPanel.Visibility = Visibility.Collapsed;
            Choose.Visibility = Visibility.Visible;
            Sites.IsEnabled = FileAlternatives.IsEnabled = Suggestions.IsEnabled = true;
            Intro.Foreground = (System.Windows.Media.Brush)FindResource("Warn");
            Intro.Text = "无法启动独立网页登录。请安装或更新 Microsoft Edge WebView2 运行时，或返回使用「导入账号」。";
        }
    }

    private void Configure(CoreWebView2 web)
    {
        var settings = web.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsStatusBarEnabled = false;
        web.IsMuted = true;
        web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            // A site login link may normally open a tab. Continue inside this profile only.
            if (!_locked && !_closed && e.IsUserInitiated && LoginOrigin(Site, e.Uri) &&
                (new Uri(e.Uri).IdnHost == "passport.bilibili.com" ||
                 Site == AccountSite.HuyaWeb && new Uri(e.Uri).IdnHost == "passport.huya.com" ||
                 Site == AccountSite.DouyuWeb && new Uri(e.Uri).IdnHost == "passport.douyu.com" ||
                 Site == AccountSite.TwitCastingWeb && new Uri(e.Uri).AbsolutePath == "/indexcaslogin.php" ||
                 Site == AccountSite.KuaishouWeb && new Uri(e.Uri).IdnHost == "passport.kuaishou.com"))
            {
                string target = e.Uri;
                Dispatcher.InvokeAsync(() =>
                {
                    if (!_closed && !_locked && _core == web)
                        try { web.Navigate(target); } catch (Exception ex) when (Expected(ex)) { }
                });
            }
        };
        web.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.BasicAuthenticationRequested += (_, e) => e.Cancel = true;
        web.ServerCertificateErrorDetected += (_, e) => e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        web.WebResourceRequested += OnlyRoom;
        // Subscribe once per browser. Re-registering for each navigation can miss
        // responses on the next page. Only a currently verified room sets the callback.
        if (Site is AccountSite.HuyaWeb or AccountSite.DouyuWeb)
            web.WebResourceResponseReceived += (sender, args) => _channelResponse?.Invoke(sender, args);
        web.NavigationStarting += Starting;
        web.NavigationCompleted += Completed;
        web.FrameNavigationStarting += (_, e) =>
        {
            if (_locked || !e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && e.Uri != "about:blank")
                e.Cancel = true;
        };
        web.ProcessFailed += (_, e) =>
        {
            if (!_closed && e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or
                CoreWebView2ProcessFailedKind.RenderProcessExited)
                Dispatcher.InvokeAsync(Dispose);
        };
    }

    internal static bool LoginOrigin(AccountSite site, string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || url.Scheme != "https" ||
            !url.IsDefaultPort || url.UserInfo.Length > 0) return false;
        return site switch
        {
            AccountSite.Bilibili => url.IdnHost is "bilibili.com" or "passport.bilibili.com" or "www.bilibili.com" or "live.bilibili.com" or
                "account.bilibili.com" or "space.bilibili.com",
            AccountSite.DouyuWeb => url.IdnHost is "www.douyu.com" or "passport.douyu.com" or "douyu.com",
            AccountSite.HuyaWeb => url.IdnHost is "www.huya.com" or "passport.huya.com" or "huya.com",
            AccountSite.KuaishouWeb => url.IdnHost is "live.kuaishou.com" or "www.kuaishou.com" or "passport.kuaishou.com",
            AccountSite.TwitCastingWeb => url.IdnHost is "twitcasting.tv" or "www.twitcasting.tv" or "ssl.twitcasting.tv",
            AccountSite.Douyin => url.IdnHost is "live.douyin.com" or "www.douyin.com" or "sso.douyin.com",
            _ => false
        };
    }

    private void Starting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (_locked)
        {
            if (e.Uri != "about:blank" && (e.Uri != _expected || e.IsRedirected)) e.Cancel = true;
            return;
        }
        if (!LoginOrigin(Site, e.Uri))
        {
            e.Cancel = true;
            Status.Text = "已拦截站外跳转。完成登录后可在这里确认，或重新打开直播站。";
            if (Site != AccountSite.Douyin && _core != null && LoginOrigin(Site, _core.Source))
                AcceptButton.IsEnabled = true;
            return;
        }
        _loginNavigation = e.NavigationId;
        AcceptButton.IsEnabled = false;
        Origin.Text = new Uri(e.Uri).GetLeftPart(UriPartial.Authority);
        Status.Text = "正在打开网站…";
    }

    private void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_closed || _locked || _core == null || e.NavigationId != _loginNavigation) return;
        if (e.IsSuccess && e.HttpStatusCode == 200 && LoginOrigin(Site, _core.Source))
        {
            Origin.Text = new Uri(_core.Source).GetLeftPart(UriPartial.Authority);
            Status.Text = _retry ?? Site switch
            {
                AccountSite.Douyin => "在网页右上角登录。确认登录后，点「使用本次会话」。",
                AccountSite.HuyaWeb or AccountSite.DouyuWeb =>
                    "请点网站的登录按钮，使用对应平台 App 扫码。登录后等页面跳转完再确认。",
                AccountSite.TwitCastingWeb => "请用网站自己的 Cas 账号登录。完成跳转后点「确认登录并使用」。",
                _ => "在网页右上角登录。等站内跳转结束，再点「确认登录并使用」。"
            };
            _retry = null;
            AcceptButton.IsEnabled = true;
        }
        else if (!AcceptButton.IsEnabled)
            Status.Text = "网站未能打开。可重新打开或取消后导入单站点授权。";
    }

    private void Reload(object sender, RoutedEventArgs e)
    {
        if (_closed || _core == null || _locked) return;
        try { _core.Navigate(_home); }
        catch (Exception ex) when (Expected(ex)) { Status.Text = "网页暂不可用，请取消后重试。"; }
    }

    private async void Accept(object sender, RoutedEventArgs e)
    {
        if (_core is not { } web || _closed || _locked || !AcceptButton.IsEnabled) return;
        try
        {
            if (!LoginOrigin(Site, web.Source)) return;
            _locked = true;
            AcceptButton.IsEnabled = ReloadButton.IsEnabled = false;
            web.Stop();
            web.Settings.IsScriptEnabled = false;
            if (Site != AccountSite.Douyin)
            {
                Checking.Visibility = Visibility.Visible;
                BrowserHost.Visibility = Visibility.Hidden;
                Status.Text = "正在核对登录状态。取消后不会添加账号。";
                Origin.Text = new Uri(_home).GetLeftPart(UriPartial.Authority);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(18));
                int status;
                try
                {
                    using var result = await ReadDocumentAsync(_home, true, limit.Token);
                    status = result.StatusCode;
                }
                catch (Exception ex) when (ex is OperationCanceledException or System.Text.Json.JsonException) { status = 0; }
                if (_closed) return;
                if (status != 200 || _signIn != WebSignIn.Confirmed)
                {
                    _retry = status switch
                    {
                        401 => "网站显示尚未登录。请完成登录，等跳转结束后再确认。",
                        429 => "网站限制了访问频率，请稍后再确认。",
                        _ => "暂时无法确认登录。可稍后重试，或取消后导入单站点授权。"
                    };
                    _locked = false;
                    web.Settings.IsScriptEnabled = true;
                    Checking.Visibility = Visibility.Collapsed;
                    BrowserHost.Visibility = Visibility.Visible;
                    ReloadButton.IsEnabled = true;
                    Reload(this, new());
                    return;
                }
            }
            Accepted = true;
            web.Navigate("about:blank");
            Hide();
        }
        catch (Exception ex) when (Expected(ex))
        {
            Accepted = false;
            if (!_closed) Close();
        }
    }

    private void ReleaseBrowser()
    {
        // Only our random, verified InPrivate profile is eligible for deletion.
        try { _core?.Profile.Delete(); }
        catch (Exception ex) when (Expected(ex)) { }
        _core = null;
        try { _view?.Dispose(); }
        catch (Exception ex) when (Expected(ex)) { }
        _view = null;
        BrowserHost.Content = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _lifetime.Cancel();
        ReleaseBrowser();
        base.OnClosed(e);
    }

    public void Dispose()
    {
        if (_closed) return;
        if (!Dispatcher.CheckAccess()) Dispatcher.InvokeAsync(Dispose);
        else Close();
    }
}
