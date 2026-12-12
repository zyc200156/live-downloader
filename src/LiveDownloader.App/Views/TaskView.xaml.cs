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

    public TaskView() => InitializeComponent();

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
    private void StopRecording(object sender, RoutedEventArgs e) => StopRequested?.Invoke(Card(sender));
    private void Retry(object sender, RoutedEventArgs e) => Board.Retry(Card(sender));
    private void Remove(object sender, RoutedEventArgs e) => Board.Remove(Card(sender));
    private void CancelAll(object sender, RoutedEventArgs e) => Board.CancelAll();
    private void ResetFilter(object sender, RoutedEventArgs e) => AllTab.IsChecked = true;
}
