using System.Windows;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.App;

public partial class MainWindow
{
    internal Func<Window, bool, string?> LogFilePicker { get; set; } = Dialogs.ChooseLog;
    private LogSnapshot? _snapshot;
    private int _page;
    private Task _export = Task.CompletedTask;
    private HistoryEntry? _recover;

    private void FitLogPreview()
    {
        DialogFrame.Width = Math.Clamp(ActualWidth - 60, 520, 800);
        RawText.Height = Math.Clamp(ActualHeight - 355, 140, 460);
    }

    private void PreviewLog()
    {
        if (Overlay.IsVisible || _closing || Logs.Exporting) return;
        _snapshot = Session.Snapshot();
        DialogTitle.Text = "导出原始日志";
        ConfirmButton.Content = "确认导出";
        RawSummary.Text = $"整个会话  ·  {_snapshot.Count:N0} 行";
        _page = 0;
        ShowPage();
        OpenOverlay(RawPanel);
        RawText.Focus();
    }

    private void PageLog(object sender, RoutedEventArgs e)
    {
        if (_snapshot == null) return;
        _page = Math.Clamp(_page + (sender == NextPage ? 1 : -1), 0, _snapshot.PageCount - 1);
        ShowPage();
    }

    private void ShowPage()
    {
        if (_snapshot == null) return;
        RawText.Text = string.Join("\r\n", _snapshot.Page(_page));
        RawText.ScrollToHome();
        PageLabel.Text = $"{_page + 1} / {_snapshot.PageCount}";
        PreviousPage.IsEnabled = _page > 0;
        NextPage.IsEnabled = _page < _snapshot.PageCount - 1;
    }

    private void SavePreview()
    {
        if (_snapshot == null) return;
        var frozen = _snapshot;
        SaveLog(frozen.Lines, frozen.Count, true);
    }

    private void SaveLog(IEnumerable<string> lines, int count, bool raw)
    {
        if (Logs.Exporting || _closing) return;
        if (count == 0) { NotifyUser("没有可导出的日志。"); return; }
        string? path = LogFilePicker(this, raw);
        if (path == null) return;
        if (raw) CloseOverlay();
        Logs.Exporting = true;
        _export = ExportAsync(path, lines, count, raw, File.Exists(path));
    }

    private async Task ExportAsync(string path, IEnumerable<string> lines, int count, bool raw, bool replace)
    {
        string message;
        try
        {
            await Task.Run(() => LogExport.Save(path, lines, replace));
            message = $"已导出 {count:N0} 行{(raw ? "原始" : "筛选")}日志";
        }
        catch (ArgumentException) { message = "请在本地文件夹中保存为 .log 或 .txt。"; }
        catch (Exception) { message = "导出失败，请检查磁盘空间、目录权限和文件占用。"; }
        finally { Logs.Exporting = false; }
        if (!_closing) NotifyUser(message);
    }

    private void ShowRecovery(HistoryEntry entry)
    {
        if (_closing || Overlay.IsVisible || !Recordings.CanChangeHistory || !entry.CanRecover) return;
        _recover = entry;
        DialogTitle.Text = "恢复片段";
        ConfirmButton.Content = "开始恢复";
        RecoverySource.Text = entry.Location;
        RecoveryDirectory.Text = Path.GetDirectoryName(entry.Location) ?? Settings.EffectiveDirectory;
        OpenOverlay(RecoveryPanel);
        CancelButton.Focus();
    }

    private void PickRecovery(object sender, RoutedEventArgs e)
    {
        if (Dialogs.ChooseFolder(this, RecoveryDirectory.Text, "选择恢复文件的保存位置") is { } path)
        {
            RecoveryDirectory.Text = path;
            Validation.Visibility = Visibility.Collapsed;
        }
    }

    private void StartRecovery()
    {
        if (_recover == null) return;
        if (!Preferences.IsLocalDirectory(RecoveryDirectory.Text))
        {
            ShowError("请选择可访问的本地目录。");
            return;
        }
        if (!Recordings.Recover(_recover, RecoveryDirectory.Text)) { ShowError("已有片段正在恢复，请稍后重试。"); return; }
        CloseOverlay();
    }

    private void ClearPreview()
    {
        _snapshot = null;
        RawText.Clear();
        _recover = null;
        RecoverySource.Text = "";
        RecoveryDirectory.Clear();
    }
}
