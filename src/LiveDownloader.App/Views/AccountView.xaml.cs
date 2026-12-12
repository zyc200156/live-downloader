using System.Windows;
using System.Windows.Controls;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.App.Views;

public partial class AccountView : UserControl
{
    internal event Action<SiteAccount?, bool>? ImportRequested;
    internal event Action<SiteAccount>? RemoveRequested;

    public AccountView() => InitializeComponent();

    private sealed class Row(SiteAccount account)
    {
        public SiteAccount Account => account;
        public string Label => $"{account}  ·  {account.Number}";
        public string Storage => account.Remembered ? "本机加密保存" : "仅本次使用";
        public bool Usable { get; } = account.Available;
        public bool Pending => Usable && !account.IsSample;
        public string Status => account.Revoked ? "授权已变化" : account.Expired ? "已过期" :
            account.IsSample ? "测试有效" : "待站点验证";
        public string Deadline => account.Expires is { } time ? $"{time.ToLocalTime():yyyy-MM-dd HH:mm} 到期" : "未标明有效期";
    }

    internal void Refresh(AccountStore store)
    {
        var rows = store.Items.Select(a => new Row(a)).ToArray();
        AccountWarning.Visibility = store.HasWarning || rows.Any(r => r.Account.Revoked) ? Visibility.Visible : Visibility.Collapsed;
        EmptyAccounts.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        AccountCount.Text = $"站点账号  ·  {rows.Length}";
        AccountList.ItemsSource = rows;
        ExpiryNote.Visibility = rows.Any(r => !r.Account.IsSample) ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool StatusChanged(AccountStore store) =>
        (store.HasWarning || store.Items.Any(a => a.Revoked)) != (AccountWarning.Visibility == Visibility.Visible) ||
        AccountList.Items.OfType<Row>().Any(r => r.Usable != r.Account.Available);

    private void Import(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(null, false);
    private void CreateSample(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(null, true);
    private void Replace(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Row row }) ImportRequested?.Invoke(row.Account, row.Account.IsSample);
    }
    private void Remove(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Row row }) RemoveRequested?.Invoke(row.Account);
    }
}
