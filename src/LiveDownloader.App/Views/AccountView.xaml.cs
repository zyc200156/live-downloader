using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.App.Views;

public partial class AccountView : UserControl
{
    internal event Action<SiteAccount?, bool>? ImportRequested;
    internal event Action<SiteAccount?>? RemoveRequested;
    internal event Action<string[]>? FilesDropped;
    internal event Action? FileRequested;
    internal event Action? WebRequested;

    private void WebLogin(object sender, RoutedEventArgs e) => WebRequested?.Invoke();

    private void ChooseAccountFile(object sender, RoutedEventArgs e) => FileRequested?.Invoke();

    public AccountView() => InitializeComponent();

    private sealed class Row(SiteAccount account)
    {
        public SiteAccount Account => account;
        public string Label => $"{account}  ·  {account.Number}";
        public string ReplaceLabel => account.IsWeb ? "重新登录" : "重新导入";
        public string Storage => account.IsWeb ? "网页登录 · 仅本次" : account.Remembered ? "本机加密保存" : account.Direct ? "SESSDATA · 仅本次" : "仅本次使用";
        public bool Usable { get; } = account.Available;
        internal WebSignIn SignIn { get; } = account.WebSignIn;
        public bool Pending => Usable && !account.IsSample && SignIn == WebSignIn.Unconfirmed;
        public string Status => account.Revoked ? "授权已变化" : account.Expired ? "已过期" :
            SignIn == WebSignIn.SignedOut ? "需重新登录" : SignIn == WebSignIn.Confirmed ? "网站已确认登录" :
            account.IsSample ? "测试有效" : "待站点验证";
        public string Deadline => account.Expires is { } time ? $"{time.ToLocalTime():yyyy-MM-dd HH:mm} 到期" :
            account.Remembered ? "未标明有效期" : $"闲置 {AccountStore.IdleMinutes} 分钟后退出";
    }

    internal void Refresh(AccountStore store)
    {
        var rows = store.Items.Select(a => new Row(a)).ToArray();
        AccountWarning.Visibility = store.HasWarning || rows.Any(r => r.Account.Revoked) ? Visibility.Visible : Visibility.Collapsed;
        EmptyAccounts.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        AccountCount.Text = $"站点账号  ·  {rows.Length}";
        SignOutAllButton.Visibility = rows.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        AccountList.ItemsSource = rows;
        ExpiryNote.Visibility = rows.Any(r => !r.Account.IsSample) ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool StatusChanged(AccountStore store) =>
        (store.HasWarning || store.Items.Any(a => a.Revoked)) != (AccountWarning.Visibility == Visibility.Visible) ||
        AccountList.Items.OfType<Row>().Any(r => r.Usable != r.Account.Available || r.SignIn != r.Account.WebSignIn);

    private void CheckDrop(object sender, DragEventArgs e)
    {
        CheckFiles(e);
        DropHint.Visibility = e.Effects == DragDropEffects.Copy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LeaveDrop(object sender, DragEventArgs e) => DropHint.Visibility = Visibility.Collapsed;

    internal static void CheckFiles(DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        try
        {
            if (e.AllowedEffects.HasFlag(DragDropEffects.Copy) && e.Data.GetDataPresent(DataFormats.FileDrop, false))
                e.Effects = DragDropEffects.Copy;
        }
        catch (ExternalException) { /* Drag source is no longer available. */ }
    }

    internal static string[] ReadDrop(DragEventArgs e)
    {
        CheckFiles(e);
        try
        {
            if (e.Effects == DragDropEffects.Copy && e.Data.GetData(DataFormats.FileDrop, false) is string[] paths)
                return paths;
        }
        catch (ExternalException) { /* Report the missing file in the import dialog. */ }
        e.Effects = DragDropEffects.None;
        return [];
    }

    private void ImportDrop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        FilesDropped?.Invoke(ReadDrop(e));
    }

    private void Import(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(null, false);
    private void CreateSample(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(null, true);
    private void Replace(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Row row }) ImportRequested?.Invoke(row.Account, row.Account.IsSample);
    }
    private void SignOutAll(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke(null);
    private void Remove(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Row row }) RemoveRequested?.Invoke(row.Account);
    }
}
