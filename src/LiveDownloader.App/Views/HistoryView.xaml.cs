using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;

namespace LiveDownloader.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();
    public event Action<string>? Feedback;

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
