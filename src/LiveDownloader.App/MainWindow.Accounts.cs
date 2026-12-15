using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.App;

public partial class MainWindow
{
    private sealed record AccountChoice(SiteAccount? Account)
    {
        public override string ToString() => Account == null ? "仅公开内容" :
            $"{Account}  ·  {Account.Number}  ·  {(Account.IsWeb ? "网页登录" : Account.Remembered ? "本机加密保存" : "仅本次使用")}";
    }

    private readonly DispatcherTimer _expiry = new() { Interval = TimeSpan.FromSeconds(1) };
    internal AccountStore Accounts { get; }
    internal Func<Window, string?> PickAuthorization { get; set; } = Dialogs.ChooseAuthorization;
    private Task _sweep = Task.CompletedTask;
    private SiteAccount? _changing;
    private AccountImport? _pendingImport;
    private bool _importForEditor;
    private LoginTarget? _importTarget;
    internal Func<string> ReadAuthorizationText { get; set; } = () => Clipboard.GetText(TextDataFormat.UnicodeText);

    private void InitializeAccounts()
    {
        Accounts.Load();
        AccountPage.Refresh(Accounts);
        AccountPage.ImportRequested += ShowImport;
        AccountPage.WebRequested += () => OpenWebsite(false);
        AccountPage.FilesDropped += DropAuthorization;
        AccountPage.FileRequested += () =>
        {
            if (!_closing && !Overlay.IsVisible && PickAuthorization(this) is { } path)
                DropAuthorization([path]);
        };
        AccountPage.RemoveRequested += ShowRemoval;
        int seconds = 0;
        _expiry.Tick += (_, _) =>
        {
            // A surviving parser or another window may still have had the lease at startup.
            if (++seconds % 5 == 0 && Accounts.CleanupPending && _sweep.IsCompleted)
                _sweep = Task.Run(Accounts.CleanTransfers);
            CheckSessionTimeouts();
            if (AccountPage.StatusChanged(Accounts))
            {
                AccountPage.Refresh(Accounts);
                if (Accounts.HasWarning && !Overlay.IsVisible)
                    NotifyUser("授权目录需要检查，请打开「账号管理」查看提示。");
            }
            Board.InvalidateAccounts();
        };
        Loaded += (_, _) => _expiry.Start();
    }

    private bool AccountBusy(SiteAccount account) =>
        Board.Cards.Any(c => c.Input?.Account == account && (c.IsBusy || c.IsRecording)) ||
        _check != null && _candidates.Any(c => c.Input.Account == account);

    internal void CheckSessionTimeouts()
    {
        if (PendingSince is long start && Environment.TickCount64 - start >= 5 * 60_000L)
        {
            ClearImport();
            ShowError("已清空闲置 5 分钟的待导入授权，请重新输入或选择。");
        }
        if (Accounts.SignOutIdle(AccountBusy) == 0) return;
        Session.ForTask().AccountChanged(true);
        AccountPage.Refresh(Accounts);
        Board.InvalidateAccounts();
        if (_changing?.Revoked == true && Overlay.IsVisible) CloseOverlay();
        if (LinkPanel.IsVisible || _importForEditor)
        {
            var previous = AccountBox.SelectedItem as AccountChoice;
            FillChoices(_edited);
            AccountBox.SelectedItem = AccountBox.Items.OfType<AccountChoice>().FirstOrDefault(c => c == previous);
        }
        if (!Overlay.IsVisible) NotifyUser("已自动退出闲置或过期的临时账号");
    }

    private void FillChoices(TaskCard? card)
    {
        var choices = new List<AccountChoice> { new(null) };
        choices.AddRange(Accounts.Items.Where(a => a.Available).Select(a => new AccountChoice(a)));
        AccountBox.ItemsSource = choices;
        // Editing a task with a removed account requires an explicit new choice, even for public mode.
        AccountBox.SelectedIndex = choices.FindIndex(c => c.Account == card?.Input?.Account);
        UpdateAccountHint();
    }

    private void AccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SignalPanel == null) return;
        Validation.Visibility = Visibility.Collapsed;
        UpdateAccountHint();
        CountLines();
    }

    private void UpdateAccountHint()
    {
        AccountHint.Text = AccountBox.SelectedItem switch
        {
            AccountChoice { Account: null } => "仅添加获准录制的直播。抖音请用 live.douyin.com 的完整直播间链接。请勿粘贴密码或 Cookie。",
            AccountChoice { Account.IsSample: true } when _edited != null => "更换测试账号后，需在「添加直播」中创建新的测试直播。",
            AccountChoice { Account.IsSample: true } => "仅用于下方的本机测试直播。重新导入测试账号后，请重新添加测试直播。",
            AccountChoice { Account: { } site } => $"仅用于{site}的 HTTPS 直播间。解析、复核和录制将使用这个账号，请确认有权录制。",
            _ => "原授权已过期、被替换或已移除，请重新选择解析账号。"
        };
    }

    private bool CanChange(SiteAccount? account)
    {
        if (account == null) return true;
        if (AccountBusy(account))
        {
            NotifyUser("该账号正在使用。请先等待相关解析、复核或录制结束。");
            return false;
        }
        return true;
    }

    private void ShowImport(SiteAccount? account, bool sample)
    {
        if (Overlay.IsVisible || _closing || !CanChange(account)) return;
        if (account?.IsWeb == true) OpenWebsite(false, account);
        else BeginImport(account, sample, false);
    }

    private readonly string _webFolder;
    internal Func<string, AccountSite?, WebLoginWindow> CreateWebWindow { get; set; } =
        (folder, site) => new WebLoginWindow(folder, site);

    private void WebForEditor(object sender, RoutedEventArgs e) => OpenWebsite(true);

    private void OpenWebsite(bool editor, SiteAccount? previous = null)
    {
        if (_closing || (editor ? !LinkPanel.IsVisible : Overlay.IsVisible) || !CanChange(previous)) return;
        var dialog = CreateWebWindow(_webFolder, previous?.Site);
        if (previous == null)
        {
            IEnumerable<Uri?> addresses = editor
                ? LinkInput.Lines(LinkBox.Text).Take(LinkInput.MaxBatch).Select(line => LinkInput.TryCreate(line, out var link) ? link.Address : null)
                : Board.Cards.Select(card => card.Input?.Address);
            dialog.Suggest(LoginTarget.Suggest(addresses), editor);
        }
        dialog.Owner = this;
        dialog.ShowDialog();
        if (!_closing && previous == null && dialog.ImportRequested)
        {
            BeginImport(null, false, editor, fileOnly: true, target: dialog.ImportTarget);
            return;
        }
        if (!dialog.Accepted || _closing || previous != null && !Accounts.Items.Contains(previous))
        {
            dialog.Dispose();
            return;
        }
        SiteAccount account;
        try { account = Accounts.OpenWeb(dialog, previous); }
        catch (InvalidOperationException)
        {
            dialog.Dispose();
            NotifyUser("会话已失效，请重新网页登录。");
            return;
        }
        Session.ForTask().AccountChanged(false);
        AccountPage.Refresh(Accounts);
        Board.InvalidateAccounts();
        if (editor)
        {
            FillChoices(_edited);
            AccountBox.SelectedItem = AccountBox.Items.OfType<AccountChoice>().Single(c => c.Account == account);
            LinkBox.Focus();
        }
        else if (account.WebSignIn == WebSignIn.Confirmed)
            NotifyUser(previous == null ? "网站已确认登录。可录画质以直播间实际返回为准。" : "网站已确认登录，请为原任务重新选择账号。");
        else NotifyUser(previous == null ? "已添加网页会话。添加直播时请选择此账号验证权限。" :
            "已更新网页会话，请为原任务重新选择账号。");
    }

    private void ImportForEditor(object sender, RoutedEventArgs e)
    {
        if (LinkPanel.IsVisible && !_closing) BeginImport(null, false, true);
    }

    private void BeginImport(SiteAccount? account, bool sample, bool forEditor,
        bool fileOnly = false, LoginTarget? target = null)
    {
        _importForEditor = forEditor;
        _importTarget = target;
        _changing = account;
        SampleTerm.SelectedIndex = 0;
        OpenOverlay(ImportPanel);
        SiteGroup.Visibility = sample ? Visibility.Collapsed : Visibility.Visible;
        SampleGroup.Visibility = sample ? Visibility.Visible : Visibility.Collapsed;
        bool allowSession = !fileOnly && (account == null || account.Site == AccountSite.Bilibili);
        ImportModes.Visibility = allowSession ? Visibility.Visible : Visibility.Collapsed;
        bool preferFile = !allowSession || account is { Direct: false } ||
            forEditor && LinkInput.Lines(LinkBox.Text).FirstOrDefault() is { } line &&
            LinkInput.TryCreate(line, out var input) && input.Host is not ("live.bilibili.com" or "bilibili.com" or "www.bilibili.com");
        (preferFile ? FileMode : DirectMode).IsChecked = true;
        UpdateImportMode();
        DialogTitle.Text = target != null ? $"导入 {target.Label} 授权" : fileOnly ? "导入单站点授权" :
            account != null ? $"重新导入账号  ·  {account.Number}" : sample ? "创建测试账号" : "导入账号";
        ConfirmButton.Content = account != null ? "重新导入" : sample ? "创建账号" : forEditor ? "导入并选用" : "导入账号";
        if (forEditor) CancelButton.Content = "返回";
        if (sample) SampleTerm.Focus();
        else if (DirectMode.IsChecked == true) SessionValue.Focus();
        else AccountFileButton.Focus();
    }

    private void ClearImport()
    {
        if (_pendingImport?.Review?.RequiresConfirmation == true)
        {
            ConfirmButton.IsEnabled = true;
            ShortcutHint.Text = "Ctrl + Enter 确认";
        }
        _pendingImport = null;
        RememberAccount.IsChecked = false;
        AcceptPartial.IsChecked = false;
        AcceptPartial.Content = null;
        PartialPanel.Visibility = Visibility.Collapsed;
        PartialReason.Text = "";
        FileTip.Visibility = Visibility.Visible;
        SessionValue.Clear();
        PendingSince = null;
        AccountFileHint.Text = "将一个授权文件拖到这里";
        PlatformHint.Text = _importTarget != null ? $"只接受 {_importTarget.Domain} 的单站点授权，导入后请用直播链接验证" :
            _changing == null ? "按域名识别单个站点，导入后需用直播链接验证" : $"本次只替换 {_changing} 授权";
        Validation.Visibility = Visibility.Collapsed;
    }

    private void CheckImportDrop(object sender, DragEventArgs e) => AccountView.CheckFiles(e);
    private void ImportDrop(object sender, DragEventArgs e) => DropAuthorization(AccountView.ReadDrop(e));

    internal void DropAuthorization(string[] paths)
    {
        if (_closing) return;
        if (Overlay.Visibility != Visibility.Visible) ShowImport(null, false);
        // The scroll viewer has no visual children until its first layout pass.
        if (Overlay.Visibility != Visibility.Visible || ImportPanel.Visibility != Visibility.Visible ||
            SiteGroup.Visibility != Visibility.Visible) return;
        FileMode.IsChecked = true;
        if (paths.Length != 1)
        {
            ClearImport();
            ShowError("一次请只拖入一个授权文件。");
            return;
        }
        PreviewImport(() => AccountImport.FromFile(paths[0]));
    }

    private void PickAccountFile(object sender, RoutedEventArgs e)
    {
        if (PickAuthorization(this) is { } path)
            PreviewImport(() => AccountImport.FromFile(path));
        else ClearImport();
    }

    private void PasteAccount(object sender, RoutedEventArgs e) =>
        PreviewImport(() => AccountImport.FromText(ReadAuthorizationText()));

    private void PreviewImport(Func<AccountImport> read)
    {
        ClearImport();
        try
        {
            var value = read();
            if (_importTarget != null && !_importTarget.Accepts(value))
            {
                ShowError($"此入口只接受 {_importTarget.Label} 的单站点授权。请检查文件或改用其他站点入口。");
                return;
            }
            if (_changing != null && !value.Matches(_changing))
            {
                ShowError("授权与原账号的平台不匹配。");
                return;
            }
            _pendingImport = value;
            PendingSince = Environment.TickCount64;
            AccountFileHint.Text = $"已识别  ·  {value.Platform}";
            if (value.Review is { } review)
            {
                var stats = new List<string> { review.Format, $"可导入 {review.Accepted} 条" };
                if (review.Inactive > 0) stats.Add($"过期或空值 {review.Inactive} 条");
                if (review.Repeated > 0) stats.Add($"重复 {review.Repeated} 条");
                PlatformHint.Text = string.Join("  ·  ", stats);
                if (review.RequiresConfirmation)
                {
                    FileTip.Visibility = Visibility.Collapsed;
                    string first = review.Incompatible == 1 ? "第" : "首处在第";
                    PartialReason.Text = $"TXT-12 · {first} {review.FirstIncompatibleLine} 行含不兼容字符。跳过后可能无法登录。";
                    AcceptPartial.Content = $"同意跳过 {review.Incompatible} 条，只导入 {review.Accepted} 条兼容记录";
                    PartialPanel.Visibility = Visibility.Visible;
                    RefreshImportConsent();
                    DialogBody.ScrollToTop();
                    AcceptPartial.Focus();
                    return;
                }
            }
            ConfirmButton.Focus();
        }
        catch (InvalidDataException ex) { ShowError(ex.Message); }
        catch (ExternalException) { ShowError("剪贴板暂不可用，请稍后再试或选择文件。"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or
            System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            ShowError("FILE-03 · 无法读取授权。请选择可访问的本机普通文件，勿选链接或云端占位文件。");
        }
    }

    private void AcknowledgePartial(object sender, RoutedEventArgs e) => RefreshImportConsent();

    private void RefreshImportConsent()
    {
        if (_pendingImport?.Review?.RequiresConfirmation != true) return;
        bool confirmed = AcceptPartial.IsChecked == true;
        ConfirmButton.IsEnabled = confirmed;
        ShortcutHint.Text = confirmed ? "Ctrl + Enter 确认" : "如要继续，请先勾选跳过";
        Validation.Visibility = Visibility.Collapsed;
    }

    private void ReturnToEditor(SiteAccount? imported)
    {
        _importForEditor = false;
        _importTarget = null;
        ClearImport();
        ShowLinkPanel();
        if (imported != null)
        {
            FillChoices(_edited);
            AccountBox.SelectedItem = AccountBox.Items.OfType<AccountChoice>().FirstOrDefault(c => c.Account == imported);
        }
        CountLines();
        LinkBox.Focus();
    }

    private void ShowRemoval(SiteAccount? account)
    {
        if (Overlay.IsVisible || _closing || !CanChange(account) ||
            account == null && Accounts.Items.Any(a => !CanChange(a))) return;
        _changing = account;
        DialogTitle.Text = account == null ? "全部退出本机" : "退出本机";
        ConfirmButton.Content = "确认退出";
        RemoveAccountText.Text = account == null ? "确定清除列表中所有账号的本机授权？" :
            $"确定移除 {account}  ·  {account.Number} 的本机授权？";
        OpenOverlay(RemoveAccountPanel);
        ShortcutHint.Visibility = Visibility.Hidden;
        CancelButton.Focus();
    }

    private void SaveAccount(bool remove)
    {
        try
        {
            bool sample = SampleGroup.Visibility == Visibility.Visible;
            SiteAccount? imported = null;
            bool remember = RememberAccount.IsChecked == true;
            if (remove)
            {
                if (_changing != null) Accounts.Remove(_changing);
                else SignOutAll();
            }
            else if (sample)
            {
                int minutes = SampleTerm.SelectedIndex switch { 1 => 1, 2 => -1, _ => 30 };
                Accounts.CreateSample(DateTimeOffset.UtcNow.AddMinutes(minutes), remember, _changing);
            }
            else if (DirectMode.IsChecked == true)
            {
                AccountImport value;
                try { value = AccountImport.FromBilibiliSession(SessionValue.Password); }
                finally { SessionValue.Clear(); }
                imported = Accounts.Import(value, false, _changing);
            }
            else if (_pendingImport != null)
                imported = Accounts.Import(_pendingImport, remember, _changing, acceptPartial: AcceptPartial.IsChecked == true);
            else { ShowError("请先选择文件、拖入文件或粘贴授权文本。"); return; }
            Session.ForTask().AccountChanged(remove);
            AccountPage.Refresh(Accounts);
            Board.InvalidateAccounts();
            if (_importForEditor)
            {
                ReturnToEditor(imported);
                return;
            }
            string message = remove ? "已退出本机，原文件未改动" :
                _changing != null ? "已替换授权，请为原任务重新选择账号" :
                sample ? "已创建测试账号" :
                _pendingImport?.Review is { RequiresConfirmation: true } review
                    ? $"已导入 {review.Accepted} 条，跳过 {review.Incompatible} 条不兼容记录。请在直播任务中选用账号验证。"
                    : "已导入，登录有效性以站点响应为准";
            CloseOverlay();
            NotifyUser(message);
        }
        catch (InvalidDataException ex) { ShowError(ex.Message); }
        catch (InvalidOperationException) { ShowError("授权已在其他窗口修改，请重启后再试。"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or CryptographicException or
            System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            ShowError("无法读取或更新授权，请检查本地文件和目录权限。");
        }
    }

    private void ResetAccountDialog()
    {
        ClearImport();
        _importForEditor = false;
        _importTarget = null;
        _changing = null;
        AccountBox.ItemsSource = null;
    }
}
