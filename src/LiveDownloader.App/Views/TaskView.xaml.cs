using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;

namespace LiveDownloader.App.Views;

public partial class TaskView : UserControl
{
    private TaskBoard Board => (TaskBoard)DataContext;
    public event Action<TaskCard?, bool>? EditRequested;
    public event Action<TaskCard>? RecordRequested;
    public event Action<TaskCard>? StopRequested;
    public event Action<TaskCard>? SimulationRequested;
    public event Action? BatchRequested;
    public event Action? StartAllRequested;
    public event Action? StopAllRequested;

    public TaskView() => InitializeComponent();

    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(TaskView));
    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        private set => SetValue(CompactProperty, value);
    }

    private void ArrangeToolbar(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 795;
        Compact = compact;
        Grid.SetRow(BatchActions, compact ? 1 : 0);
        BatchActions.Margin = compact ? new Thickness(0, 10, 0, 0) : new Thickness(0, 0, 0, 7);
    }

    private void SelectFilter(object sender, RoutedEventArgs e)
    {
        if (DataContext is TaskBoard board && sender is RadioButton { CommandParameter: TaskGroup group })
            board.Filter = group;
    }

    public void ShowAdded(TaskCard? edited, int firstNewIndex)
    {
        AllTab.IsChecked = true;
        Board.Filter = TaskGroup.All;
        var item = edited ?? Board.Cards[firstNewIndex];
        TaskList.ScrollIntoView(item);
    }

    private static TaskCard Card(object sender) => (TaskCard)((FrameworkElement)sender).DataContext;
    private void Add(object sender, RoutedEventArgs e) => EditRequested?.Invoke(null, false);
    private void Paste(object sender, RoutedEventArgs e) => EditRequested?.Invoke(null, true);
    private void Edit(object sender, RoutedEventArgs e) => EditRequested?.Invoke(Card(sender), false);
    private void Stop(object sender, RoutedEventArgs e) => Board.Cancel(Card(sender));
    private void Record(object sender, RoutedEventArgs e) => RecordRequested?.Invoke(Card(sender));
    private void Simulate(object sender, RoutedEventArgs e) => SimulationRequested?.Invoke(Card(sender));
    private void StopRecording(object sender, RoutedEventArgs e) => StopRequested?.Invoke(Card(sender));
    private void ShowFilter(object sender, RoutedEventArgs e) => BatchRequested?.Invoke();
    private void StartAll(object sender, RoutedEventArgs e) => StartAllRequested?.Invoke();
    private void StopAll(object sender, RoutedEventArgs e) => StopAllRequested?.Invoke();
    private void Retry(object sender, RoutedEventArgs e) => Board.Retry(Card(sender));
    private void Remove(object sender, RoutedEventArgs e) => Board.Remove(Card(sender));
    private void CancelAll(object sender, RoutedEventArgs e) => Board.CancelAll();
    private void ResetFilter(object sender, RoutedEventArgs e) => AllTab.IsChecked = true;
}
