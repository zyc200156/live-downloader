using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using Microsoft.Win32;

namespace LiveDownloader.App.Views;

internal static class Dialogs
{
    public static string? ChooseFolder(Window owner, string current, string title)
    {
        var dialog = new OpenFolderDialog { Multiselect = false, Title = title, AddToRecent = false };
        if (Preferences.IsLocalDirectory(current)) dialog.InitialDirectory = current;
        try { return dialog.ShowDialog(owner) == true ? dialog.FolderName : null; }
        catch (Exception e) when (e is COMException or InvalidOperationException or Win32Exception)
        {
            MessageBox.Show(owner, "无法打开系统文件夹选择器，请稍后重试。", "选择目录",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    public static string? ChooseAuthorization(Window owner)
    {
        var dialog = new OpenFileDialog
        {
            AddToRecent = false, Multiselect = false, DereferenceLinks = false, CheckFileExists = true,
            Filter = "站点授权文件 (*.txt, *.json)|*.txt;*.json", Title = "选择一个站点的授权文件"
        };
        try { return dialog.ShowDialog(owner) == true ? dialog.FileName : null; }
        catch (Exception e) when (e is COMException or InvalidOperationException or Win32Exception)
        {
            MessageBox.Show(owner, "无法打开系统文件选择器，请稍后重试。", "选择授权文件",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    public static string? ChooseLog(Window owner, bool raw)
    {
        var dialog = new SaveFileDialog
        {
            AddToRecent = false, AddExtension = true, DefaultExt = ".log", OverwritePrompt = true,
            Filter = "日志文件 (*.log)|*.log|文本文件 (*.txt)|*.txt",
            Title = raw ? "导出原始日志" : "导出筛选日志",
            FileName = $"LiveDownloader-{(raw ? "raw" : "filtered")}-{DateTime.Now:yyyyMMdd-HHmmss}.log"
        };
        try { return dialog.ShowDialog(owner) == true ? dialog.FileName : null; }
        catch (Exception e) when (e is COMException or InvalidOperationException or Win32Exception)
        {
            MessageBox.Show(owner, "无法打开保存窗口，请稍后重试。", "导出日志", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    public static bool PlayMedia(string path) =>
        HistoryStore.IsMediaPath(path) && Preferences.IsLocalDirectory(Path.GetDirectoryName(path)) &&
        File.Exists(path) && Open(path);

    public static bool OpenFolder(string path) => Preferences.IsLocalDirectory(path) && Open(path);

    private static bool Open(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "open" });
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
