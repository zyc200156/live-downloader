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
    internal bool Accepted { get; private set; }
    public AccountSite Site { get; private set; }
    bool IWebRoomSession.Closed => _closed;
    internal event Action<CoreWebView2>? BrowserReady;
    internal Func<string, Task<CoreWebView2Environment>> CreateEnvironment { get; set; } =
        folder => CoreWebView2Environment.CreateAsync(null, folder);

    internal WebLoginWindow(string folder, AccountSite? previous)
    {
        InitializeComponent();
        _folder = Path.GetFullPath(folder);
        if (previous == AccountSite.Bilibili) DouyinButton.Visibility = Visibility.Collapsed;
        if (previous == AccountSite.Douyin) BiliButton.Visibility = Visibility.Collapsed;
        if (previous != null) Intro.Text = "这将替换本机的网页会话。取消会保留原账号。";
    }

    private void Bili(object sender, RoutedEventArgs e) => Start(AccountSite.Bilibili);
    private void Douyin(object sender, RoutedEventArgs e) => Start(AccountSite.Douyin);
    private void Cancel(object sender, RoutedEventArgs e) => Close();

    private static bool Expected(Exception ex) => ex is WebView2RuntimeNotFoundException or COMException or
        InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or
        DllNotFoundException or NotSupportedException or TypeInitializationException or BadImageFormatException;

    private async void Start(AccountSite site)
    {
        if (_view != null || _closed || !BiliButton.IsEnabled) return;
        Site = site;
        BiliButton.IsEnabled = DouyinButton.IsEnabled = false;
        Intro.Text = "正在启动独立登录窗口…";
        _home = site == AccountSite.Bilibili ? "https://passport.bilibili.com/login" : "https://live.douyin.com/";
        SiteName.Text = site == AccountSite.Bilibili ? "哔哩哔哩" : "抖音";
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
            BiliButton.IsEnabled = DouyinButton.IsEnabled = true;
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
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.BasicAuthenticationRequested += (_, e) => e.Cancel = true;
        web.ServerCertificateErrorDetected += (_, e) => e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        web.NavigationStarting += Starting;
        web.NavigationCompleted += Completed;
        web.FrameNavigationStarting += (_, e) =>
        {
            if (Accepted || !e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && e.Uri != "about:blank")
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
            AccountSite.Bilibili => url.IdnHost is "passport.bilibili.com" or "www.bilibili.com" or "live.bilibili.com",
            AccountSite.Douyin => url.IdnHost is "live.douyin.com" or "www.douyin.com" or "sso.douyin.com",
            _ => false
        };
    }

    private void Starting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (Accepted)
        {
            if (e.Uri != "about:blank" && (e.Uri != _expected || e.IsRedirected)) e.Cancel = true;
            return;
        }
        if (!LoginOrigin(Site, e.Uri))
        {
            e.Cancel = true;
            Status.Text = "已拦截其他网站或外部应用。请在当前网站内完成登录。";
            return;
        }
        AcceptButton.IsEnabled = false;
        Origin.Text = new Uri(e.Uri).GetLeftPart(UriPartial.Authority);
        Status.Text = "正在打开网站…";
    }

    private void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_closed || Accepted || _core == null) return;
        if (e.IsSuccess && e.HttpStatusCode == 200 && LoginOrigin(Site, _core.Source))
        {
            Origin.Text = new Uri(_core.Source).GetLeftPart(UriPartial.Authority);
            Status.Text = Site == AccountSite.Douyin ? "在网页右上角登录。确认登录后，点「使用本次会话」。" :
                "请在网站内完成登录，再点「使用本次会话」。";
            AcceptButton.IsEnabled = true;
        }
        else if (!AcceptButton.IsEnabled)
            Status.Text = "网站未能打开。可重新打开或取消后导入单站点授权。";
    }

    private void Reload(object sender, RoutedEventArgs e)
    {
        if (_closed || _core == null || Accepted) return;
        try { _core.Navigate(_home); }
        catch (Exception ex) when (Expected(ex)) { Status.Text = "网页暂不可用，请取消后重试。"; }
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (_core == null || _closed || !AcceptButton.IsEnabled || Accepted) return;
        try
        {
            if (!LoginOrigin(Site, _core.Source)) return;
            _core.Stop();
            _core.Settings.IsScriptEnabled = false;
            _core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            _core.WebResourceRequested += OnlyRoom;
            Accepted = true;
            _core.Navigate("about:blank");
            Hide();
        }
        catch (Exception ex) when (Expected(ex)) { Accepted = false; Close(); }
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
