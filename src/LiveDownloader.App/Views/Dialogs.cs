using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using LiveDownloader.Core;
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

    public static bool OpenFolder(string path)
    {
        if (!Preferences.IsLocalDirectory(path)) return false;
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
