using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.App;

public partial class MainWindow
{
    private sealed record AccountChoice(SiteAccount? Account)
    {
        public override string ToString() => Account == null ? "仅公开内容" :
            $"{Account}  ·  {Account.Number}  ·  {(Account.Remembered ? "本机加密保存" : "仅本次使用")}";
    }

    private readonly DispatcherTimer _expiry = new() { Interval = TimeSpan.FromSeconds(1) };
    internal AccountStore Accounts { get; }
    internal Func<Window, string?> PickAuthorization { get; set; } = Dialogs.ChooseAuthorization;
    private Task _sweep = Task.CompletedTask;
    private SiteAccount? _changing;
    private AccountImport? _pendingImport;
    private bool _importForEditor;
    internal Func<string> ReadAuthorizationText { get; set; } = () => Clipboard.GetText(TextDataFormat.UnicodeText);

    private void InitializeAccounts()
    {
        Accounts.Load();
        AccountPage.Refresh(Accounts);
        AccountPage.ImportRequested += ShowImport;
        AccountPage.FilesDropped += DropAuthorization;
        AccountPage.RemoveRequested += ShowRemoval;
        int seconds = 0;
        _expiry.Tick += (_, _) =>
        {
            // A surviving parser or another window may still have had the lease at startup.
            if (++seconds % 5 == 0 && Accounts.CleanupPending && _sweep.IsCompleted)
                _sweep = Task.Run(Accounts.CleanTransfers);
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
            AccountChoice { Account: null } => "仅添加获准录制的直播。需要登录时可直接导入账号。请勿在链接框粘贴密码或 Cookie。",
            AccountChoice { Account.IsSample: true } when _edited != null => "更换测试账号后，需在「添加直播」中创建新的测试直播。",
            AccountChoice { Account.IsSample: true } => "仅用于下方的本机测试直播。重新导入测试账号后，请重新添加测试直播。",
            AccountChoice { Account: { } site } => $"仅用于{site}的 HTTPS 直播间。解析、复核和录制将使用这个账号，请确认有权录制。",
            _ => "原授权已过期、被替换或已移除，请重新选择解析账号。"
        };
    }

    private bool CanChange(SiteAccount? account)
    {
        if (account == null) return true;
        if (Board.Cards.Any(c => c.Input?.Account == account && (c.IsBusy || c.IsRecording)))
        {
            NotifyUser("该账号正在使用。请先停止相关解析或录制。");
            return false;
        }
        return true;
    }

    private void ShowImport(SiteAccount? account, bool sample)
    {
        if (Overlay.IsVisible || _closing || !CanChange(account)) return;
        BeginImport(account, sample, false);
    }

    private void ImportForEditor(object sender, RoutedEventArgs e)
    {
        if (LinkPanel.IsVisible && !_closing) BeginImport(null, false, true);
    }

    private void BeginImport(SiteAccount? account, bool sample, bool forEditor)
    {
        _importForEditor = forEditor;
        _changing = account;
        RememberAccount.IsChecked = false;
        SampleTerm.SelectedIndex = 0;
        RememberHint.Text = account?.Remembered == true
            ? "不勾选将删除上次保存的授权，仅在本次使用新授权。勾选后由当前 Windows 用户加密保存。"
            : "默认仅本次使用。勾选后由当前 Windows 用户加密保存。解析时会创建临时副本，结束后清理。";
        OpenOverlay(ImportPanel);
        ClearImport();
        FileGroup.Visibility = sample ? Visibility.Collapsed : Visibility.Visible;
        SampleGroup.Visibility = sample ? Visibility.Visible : Visibility.Collapsed;
        DialogTitle.Text = account != null ? $"重新导入账号  ·  {account.Number}" : sample ? "创建测试账号" : "导入账号";
        ConfirmButton.Content = account != null ? "重新导入" : sample ? "创建账号" : forEditor ? "导入并选用" : "导入账号";
        if (forEditor) CancelButton.Content = "返回";
        if (sample) SampleTerm.Focus();
        else AccountFileButton.Focus();
    }

    private void ClearImport()
    {
        _pendingImport = null;
        AccountFileHint.Text = "将一个授权文件拖到这里";
        PlatformHint.Text = _changing == null ? "自动识别哔哩哔哩或 YouTube" : $"本次只替换 {_changing} 授权";
        Validation.Visibility = Visibility.Collapsed;
    }

    private void CheckImportDrop(object sender, DragEventArgs e) => AccountView.CheckFiles(e);
    private void ImportDrop(object sender, DragEventArgs e) => DropAuthorization(AccountView.ReadDrop(e));

    internal void DropAuthorization(string[] paths)
    {
        if (_closing) return;
        if (!Overlay.IsVisible) ShowImport(null, false);
        if (!FileGroup.IsVisible) return;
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
    }

    private void PasteAccount(object sender, RoutedEventArgs e) =>
        PreviewImport(() => AccountImport.FromText(ReadAuthorizationText()));

    private void PreviewImport(Func<AccountImport> read)
    {
        ClearImport();
        try
        {
            var value = read();
            if (_changing != null && value.Site != _changing.Site)
            {
                ShowError("授权与原账号的平台不匹配。");
                return;
            }
            _pendingImport = value;
            AccountFileHint.Text = $"已识别  ·  {value.Platform}";
            PlatformHint.Text = "请确认平台。登录状态以站点响应为准。";
            ConfirmButton.Focus();
        }
        catch (InvalidDataException ex) { ShowError(ex.Message); }
        catch (ExternalException) { ShowError("剪贴板暂不可用，请稍后再试或选择文件。"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or
            System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            ShowError("无法读取授权。请选择可访问的本机文件。");
        }
    }

    private void ReturnToEditor(SiteAccount? imported)
    {
        _importForEditor = false;
        _pendingImport = null;
        RememberAccount.IsChecked = false;
        ShowLinkPanel();
        if (imported != null)
        {
            FillChoices(_edited);
            AccountBox.SelectedItem = AccountBox.Items.OfType<AccountChoice>().FirstOrDefault(c => c.Account == imported);
        }
        CountLines();
        LinkBox.Focus();
    }

    private void ShowRemoval(SiteAccount account)
    {
        if (Overlay.IsVisible || _closing || !CanChange(account)) return;
        _changing = account;
        DialogTitle.Text = "移除账号";
        ConfirmButton.Content = "确认移除";
        RemoveAccountText.Text = $"确定移除 {account}  ·  {account.Number} 的本机授权？";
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
            if (remove) Accounts.Remove(_changing!);
            else if (sample)
            {
                int minutes = SampleTerm.SelectedIndex switch { 1 => 1, 2 => -1, _ => 30 };
                Accounts.CreateSample(DateTimeOffset.UtcNow.AddMinutes(minutes), remember, _changing);
            }
            else if (_pendingImport != null) imported = Accounts.Import(_pendingImport, remember, _changing);
            else { ShowError("请先选择文件、拖入文件或粘贴授权文本。"); return; }
            Session.ForTask().AccountChanged(remove);
            AccountPage.Refresh(Accounts);
            Board.InvalidateAccounts();
            if (_importForEditor)
            {
                ReturnToEditor(imported);
                return;
            }
            string message = remove ? "已移除本机授权，原文件未改动" :
                _changing != null ? "已替换授权，请为原任务重新选择账号" :
                sample ? "已创建测试账号" : "已导入，登录有效性以站点响应为准";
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
        _pendingImport = null;
        _importForEditor = false;
        _changing = null;
        AccountBox.ItemsSource = null;
        RememberAccount.IsChecked = false;
    }
}
