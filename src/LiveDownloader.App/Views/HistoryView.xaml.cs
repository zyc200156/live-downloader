using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;

namespace LiveDownloader.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        HistoryList.SelectionChanged += (_, _) => RefreshSelection();
        ((INotifyCollectionChanged)HistoryList.Items).CollectionChanged += (_, _) => RefreshSelection();
        RefreshSelection();
    }
    public event Action<string>? Feedback;
    public event Action<HistoryEntry>? RecoveryRequested;
    public event Action<HistoryEntry[]>? ClearRequested;

    private void RefreshSelection()
    {
        int count = HistoryList.SelectedItems.Count;
        BatchActions.Visibility = HistoryList.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SelectAllHistory.Content = count == HistoryList.Items.Count ? "取消全选" : "全选";
        ClearSelected.IsEnabled = count > 0;
        ClearLabel.Text = count == 0 ? "清除所选" : $"清除所选  ·  {count}";
    }

    private void ToggleAll(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItems.Count == HistoryList.Items.Count) HistoryList.UnselectAll();
        else HistoryList.SelectAll();
    }

    private void ClearOne(object sender, RoutedEventArgs e) =>
        ClearRequested?.Invoke([(HistoryEntry)((Button)sender).DataContext]);

    private void ClearSelection(object sender, RoutedEventArgs e)
    {
        var selected = HistoryList.SelectedItems.Cast<HistoryEntry>().OrderByDescending(e => e.Result.Started);
        ClearRequested?.Invoke(selected.ToArray());
    }

    private void Recover(object sender, RoutedEventArgs e) =>
        RecoveryRequested?.Invoke((HistoryEntry)((Button)sender).DataContext);

    private void CancelRecovery(object sender, RoutedEventArgs e) => ((RecordingCenter)DataContext).CancelRecovery();

    private void OpenDirectory(object sender, RoutedEventArgs e)
    {
        var entry = (HistoryEntry)((Button)sender).DataContext;
        if (Path.GetDirectoryName(entry.Result.FilePath) is not { } folder || !Dialogs.OpenFolder(folder))
            Feedback?.Invoke("找不到录制目录，请检查磁盘连接或文件位置。");
    }

    private void Play(object sender, RoutedEventArgs e)
    {
        var entry = (HistoryEntry)((Button)sender).DataContext;
        if (!entry.Result.Playable || !Dialogs.PlayMedia(entry.Result.FilePath!))
            Feedback?.Invoke("无法播放，请检查文件是否已移动，以及是否安装了对应的播放器。");
    }
}
