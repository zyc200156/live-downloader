using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace LiveDownloader.App;

public partial class MainWindow
{
    internal long? PendingSince { get; set; }

    private void ChangeImportMode(object sender, RoutedEventArgs e) => UpdateImportMode();

    private void UpdateImportMode()
    {
        ClearImport();
        bool sample = SampleGroup.Visibility == Visibility.Visible;
        bool direct = !sample && DirectMode.IsChecked == true;
        DirectGroup.Visibility = direct ? Visibility.Visible : Visibility.Collapsed;
        FileGroup.Visibility = direct ? Visibility.Collapsed : Visibility.Visible;
        RememberAccount.Visibility = direct ? Visibility.Collapsed : Visibility.Visible;
        ImportGuide.Visibility = Visibility.Collapsed;
        GuideButton.Visibility = direct ? Visibility.Visible : Visibility.Collapsed;
        GuideButton.Content = "如何授权和准备文件？";
        FileGuideButton.Content = "格式说明";
        string replace = _changing?.Remembered == true ? "本次确认后将清除原有加密授权。" : "";
        RememberHint.Text = direct
            ? replace + "闲置 30 分钟或关闭程序后退出本机。解析时创建受限临时副本，结束后清理。不会注销网站。"
            : (_changing?.Remembered == true ? "不勾选会清除原有加密授权。" : "") +
                (sample ? "测试账号默认仅本次使用。" : "默认闲置 30 分钟后退出，解析时临时副本用完即清。") +
                "勾选后由当前 Windows 用户加密保存，需手动退出。";
        DialogBody.ScrollToTop();
    }

    private void ToggleGuide(object sender, RoutedEventArgs e)
    {
        bool show = ImportGuide.Visibility != Visibility.Visible;
        ImportGuide.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        GuideButton.Content = show ? "收起说明" : "如何授权和准备文件？";
        FileGuideButton.Content = show ? "收起说明" : "格式说明";
        if (show)
        {
            ImportGuide.UpdateLayout();
            ImportGuide.BringIntoView();
        }
    }

    private void ClearSessionError(object sender, RoutedEventArgs e)
    {
        using var input = SessionValue.SecurePassword;
        PendingSince = input.Length == 0 ? null : Environment.TickCount64;
        Validation.Visibility = Visibility.Collapsed;
    }

    // Intercept the command, before the single-line editor can normalize the clipboard.
    // One explicit paste replaces the entire value, never a truncated selection.
    private void CheckSessionPaste(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste) return;
        e.Handled = true;
        if (SessionValue.IsVisible && SessionValue.IsEnabled) PasteSessionValue();
    }

    internal void PasteSessionValue()
    {
        SessionValue.Clear();
        try
        {
            string text = ReadAuthorizationText();
            if (text.Length is > 0 and <= 4105 && !text.Any(char.IsControl))
            {
                SessionValue.Password = text;
                SessionValue.SelectAll();
                return;
            }
            ShowError("只接受单行的 SESSDATA，未粘贴此内容。");
        }
        catch (ExternalException) { ShowError("剪贴板暂不可用，请稍后再试。"); }
    }

    private void SignOutAll()
    {
        try
        {
            foreach (var account in Accounts.Items.ToArray())
                Accounts.Remove(account);
        }
        finally
        {
            // A locked or replaced file must never leave already removed accounts selectable.
            AccountPage.Refresh(Accounts);
            Board.InvalidateAccounts();
        }
    }
}
