using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;

namespace LiveDownloader.App.Views;

public partial class SettingsView : UserControl
{
    private SettingsViewModel Model => (SettingsViewModel)DataContext;
    public event Action<string>? Feedback;
    public event Action? UpdateRequested;
    public event Action? TemporaryRequested;
    public event Action? RestoreRequested;
    public SettingsView() => InitializeComponent();

    private void Browse(object sender, RoutedEventArgs e)
    {
        if (Dialogs.ChooseFolder(Window.GetWindow(this), Model.DirectoryDraft, "选择默认保存位置") is { } folder)
            Model.DirectoryDraft = folder;
    }

    public void SaveChanges()
    {
        if (Model.HasChanges)
            Feedback?.Invoke(Model.Save() ?? "偏好设置已保存");
    }

    private void UpdateTool(object sender, RoutedEventArgs e) => UpdateRequested?.Invoke();

    private void Save(object sender, RoutedEventArgs e) => SaveChanges();
    private void Discard(object sender, RoutedEventArgs e) => Model.Discard();
    private void Temporary(object sender, RoutedEventArgs e) => TemporaryRequested?.Invoke();
    private void Restore(object sender, RoutedEventArgs e) => RestoreRequested?.Invoke();
}
