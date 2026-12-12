using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LiveDownloader.App.ViewModels;

namespace LiveDownloader.App.Views;

public partial class LogView : UserControl
{
    private readonly DispatcherTimer _updates = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(300) };
    public event Action? PreviewRequested;
    public event Action<string[]>? ExportRequested;

    public LogView()
    {
        InitializeComponent();
        _updates.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { Refresh(force: true); _updates.Start(); }
            else _updates.Stop();
        };
        Unloaded += (_, _) => _updates.Stop();
    }

    private void Refresh(bool force = false)
    {
        if (DataContext is not LogViewModel model || !IsVisible) return;
        if ((model.Refresh() || force) && model.Follow && !model.Empty)
            Lines.ScrollIntoView(model.Rows.GetItemAt(model.Rows.Count - 1));
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
    }

    private void Follow(object sender, RoutedEventArgs e)
    {
        var model = (LogViewModel)DataContext;
        model.Follow = !model.Follow;
        Refresh(force: true);
    }

    private void ReviewEarlier(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta > 0) ((LogViewModel)DataContext).Follow = false;
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        Search.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        var model = (LogViewModel)DataContext;
        model.Refresh();
        ExportRequested?.Invoke(model.Filtered());
    }

    private void Preview(object sender, RoutedEventArgs e) => PreviewRequested?.Invoke();
}
