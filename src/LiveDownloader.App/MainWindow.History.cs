using System.Windows;
using LiveDownloader.App.ViewModels;

namespace LiveDownloader.App;

public partial class MainWindow
{
    private void ShowClearHistory(HistoryEntry[] entries)
    {
        if (_closing || Overlay.IsVisible || !Recordings.CanChangeHistory || entries.Length == 0) return;
        // Freeze the exact rows shown in this confirmation. Never re-evaluate "all" on submit.
        ClearHistoryItems.ItemsSource = entries;
        int fragments = entries.Count(entry => entry.CanRecover);
        ClearHistoryHint.Text = fragments == 0 ? "清除后无法撤销。新完成的录制不受影响。" :
            $"其中 {fragments} 条记录有恢复入口，清除后将失去该入口。\n如需恢复，请先取消并选择「恢复片段」。";
        DialogTitle.Text = $"清除 {entries.Length} 条录制历史？";
        ConfirmButton.Content = "确认清除";
        OpenOverlay(ClearHistoryPanel);
        ShortcutHint.Visibility = Visibility.Hidden;
        CancelButton.Focus();
    }

    private void ConfirmClearHistory()
    {
        if (ClearHistoryItems.ItemsSource is not HistoryEntry[] entries ||
            !Recordings.ClearHistory(entries))
        {
            ShowError("历史记录已变化或正在处理，请取消后重新选择。");
            return;
        }
        CloseOverlay();
    }
}
