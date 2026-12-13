using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;
using LiveDownloader.Core.Updates;

namespace LiveDownloader.App;

public partial class MainWindow : Window
{
    public string DisplayVersion => "v" + typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
    public SettingsViewModel Settings { get; }
    public RecordingCenter Recordings { get; }
    public TaskBoard Board { get; }
    public SessionLog Session { get; } = new();
    public LogViewModel Logs { get; }
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };
    private TaskCard? _edited;
    private IInputElement? _previousFocus;
    private bool _closing;
    private bool _readyToClose;

    public MainWindow() : this(PreferenceStore.ForCurrentUser(),
        new YtDlpProbe(Path.Combine(AppContext.BaseDirectory, "tools", "yt-dlp.exe"))) { }

    public MainWindow(PreferenceStore store, IStreamProbe probe, IRecorder? recorder = null,
        ParserInstallation? updates = null)
    {
        Logs = new LogViewModel(Session);
        Settings = new SettingsViewModel(store);
        Board = new TaskBoard(probe, () => Settings.DefaultHeight, log: Session);
        Recordings = new RecordingCenter(recorder ?? new Recorder(probe, Path.Combine(AppContext.BaseDirectory, "tools")),
            new HistoryStore(store.HistoryDirectory), Settings.RecordingLimit, Session);
        Settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.RecordingLimit))
                Recordings.Limit = Settings.RecordingLimit;
        };
        updates ??= (probe as YtDlpProbe)?.Installation;
        Updates = new(updates ?? new ParserInstallation(Path.Combine(AppContext.BaseDirectory, "tools", "yt-dlp.exe")),
            BusyForUpdate, Session.ForTask());
        Accounts = new(store.AccountDirectory, new WindowsAccountProtection());
        _webFolder = Path.Combine(Path.GetDirectoryName(store.AccountDirectory)!, "WebSessions");
        InitializeComponent();
        InitializeAccounts();
        DataContext = this;
        InitializeUpdates(updates != null);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 12);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 12);
        TaskPage.EditRequested += ShowEditor;
        TaskPage.RecordRequested += ShowRecording;
        TaskPage.SimulationRequested += ShowSimulation;
        TaskPage.StopRequested += card => ShowStop([card], false, false);
        TaskPage.BatchRequested += ShowBatchFilter;
        TaskPage.StartAllRequested += () => ShowRecording(null);
        TaskPage.StopAllRequested += () => ShowStop(Recordings.Stoppable, false, true);
        HistoryPage.Feedback += NotifyUser;
        HistoryPage.RecoveryRequested += ShowRecovery;
        HistoryPage.ClearRequested += ShowClearHistory;
        Recordings.ClearFinished += text => { if (!_closing) NotifyUser(text); };
        LogPage.PreviewRequested += PreviewLog;
        LogPage.ExportRequested += lines => SaveLog(lines, lines.Length, false);
        Recordings.Finished += OnRecordingFinished;
        Recordings.RecoveryFinished += text =>
        {
            if (_closing) return;
            Settings.NotifyFolder();
            NotifyUser(text);
        };
        Recordings.ActiveChanged += Board.RecordingsChanged;
        Board.TestRemoved += ReleaseSignal;
        SettingsPage.Feedback += NotifyUser;
        SettingsPage.TemporaryRequested += ShowTemporary;
        SettingsPage.RestoreRequested += Restore;
        _timer.Tick += (_, _) => HideToast();
        if (Settings.StartupWarning is { } warning)
            Loaded += (_, _) => NotifyUser(warning);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int dark = 1;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
        }
    }

    private void AdjustLayout(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 1010;
        if (RawPanel?.IsVisible == true) FitLogPreview();
        RailColumn.Width = new GridLength(compact ? 174 : 202);
        bool shortWindow = e.NewSize.Height < 590;
        LinkBox.Height = shortWindow ? 64 : 100;
        SignalDescription.Visibility = shortWindow ? Visibility.Collapsed : Visibility.Visible;
        BrandRow.Margin = shortWindow ? new Thickness(6, 14, 0, 15) : new Thickness(6, 27, 0, 35);
        Brand.FontSize = compact ? 12 : 15;
        ContentGrid.Margin = compact ? new Thickness(17, 19, 17, 0) : new Thickness(30, 28, 30, 0);
        SummaryArea.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (_closing) return;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (Overlay.IsVisible)
        {
            if (e.Key == Key.Escape) CancelDialog();
            else if (ctrl && e.Key == Key.Enter)
            {
                if (!RemoveAccountPanel.IsVisible && !ClearHistoryPanel.IsVisible) Submit();
            }
            else return;
        }
        else if (ctrl && e.Key == Key.N) ShowEditor(null, false);
        else if (ctrl && e.Key == Key.S && ShowSettings.IsChecked == true) SettingsPage.SaveChanges();
        else return;
        e.Handled = true;
    }

    private void ShowEditor(TaskCard? card, bool paste)
    {
        if (Updates.Installing) { NotifyUser("yt-dlp 正在更新，完成后即可添加直播。"); return; }
        ShowTasks.IsChecked = true;
        _edited = card;
        ShowLinkPanel();
        FillChoices(card);
        LinkBox.Text = card?.EditValue ?? "";
        if (paste)
        {
            try { LinkBox.Text = Clipboard.GetText(); }
            catch (ExternalException) { ShowError("剪贴板被占用，请手动粘贴。"); }
        }
        CountLines();
        LinkBox.Focus();
        LinkBox.SelectAll();
    }

    private void ShowLinkPanel()
    {
        DialogTitle.Text = _edited == null ? "添加直播" : $"修改链接  {_edited.NumberText}";
        LineHint.Text = _edited == null ? "每行一条，最多 20 条" : "请填写一条链接";
        ConfirmButton.Content = _edited == null ? "解析并添加" : "重新解析";
        OpenOverlay(LinkPanel);
    }

    private void ShowTemporary()
    {
        _edited = null;
        DialogTitle.Text = "设置临时目录";
        ConfirmButton.Content = "本次使用";
        TemporaryPath.Text = Settings.EffectiveDirectory;
        OpenOverlay(TemporaryPanel);
        BrowseTemporary.Focus();
    }

    private void OpenOverlay(FrameworkElement panel)
    {
        HideToast();
        if (!Overlay.IsVisible) _previousFocus = Keyboard.FocusedElement;
        Validation.Visibility = Visibility.Collapsed;
        DialogFrame.Width = 512;
        if (panel == RawPanel) FitLogPreview();
        foreach (var child in new FrameworkElement[]
            { LinkPanel, TemporaryPanel, RecordPanel, StopPanel, FilterPanel, RawPanel, RecoveryPanel, DropPanel,
              ImportPanel, RemoveAccountPanel, ClearHistoryPanel, UpdatePanel })
            child.Visibility = child == panel ? Visibility.Visible : Visibility.Collapsed;
        DialogBody.ScrollToTop();
        ConfirmButton.IsEnabled = true;
        CancelButton.Content = "取消";
        CancelButton.Visibility = Visibility.Visible;
        ShortcutHint.Visibility = panel == StopPanel ? Visibility.Hidden : Visibility.Visible;
        Workspace.IsEnabled = false;
        Overlay.Visibility = Visibility.Visible;
    }

    private void UpdateCount(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (IsInitialized) CountLines();
    }

    private void CountLines()
    {
        int count = LinkInput.Lines(LinkBox.Text).Length;
        LineCount.Text = $"{count} 条";
        Placeholder.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DouyinDemoButton.Visibility = AccountBox.SelectedItem is AccountChoice { Account: null }
            ? Visibility.Visible : Visibility.Collapsed;
        SignalPanel.Visibility = count == 0 && _edited == null && AccountBox.SelectedItem is AccountChoice
            { Account: null or { IsSample: true } } ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Dismiss(object sender, RoutedEventArgs e) => CancelDialog();

    private void CancelDialog()
    {
        if (_importForEditor) ReturnToEditor(null);
        else CloseOverlay();
    }
    private void Confirm(object sender, RoutedEventArgs e) => Submit();

    private void Submit()
    {
        if (!ConfirmButton.IsEnabled || !Overlay.IsVisible) return;
        if (UpdatePanel.Visibility == Visibility.Visible) { ConfirmUpdate(); return; }
        if (ImportPanel.Visibility == Visibility.Visible) { SaveAccount(false); return; }
        if (RemoveAccountPanel.Visibility == Visibility.Visible) { SaveAccount(true); return; }
        if (DropPanel.Visibility == Visibility.Visible) { SimulateDisconnect(); return; }
        if (RawPanel.Visibility == Visibility.Visible) { SavePreview(); return; }
        if (RecoveryPanel.Visibility == Visibility.Visible) { StartRecovery(); return; }
        if (ClearHistoryPanel.Visibility == Visibility.Visible) { ConfirmClearHistory(); return; }
        if (FilterPanel.Visibility == Visibility.Visible) { ApplyBatchFilter(); return; }
        if (RecordPanel.Visibility == Visibility.Visible) { StartRecording(); return; }
        if (StopPanel.Visibility == Visibility.Visible) { ConfirmStop(); return; }
        if (TemporaryPanel.Visibility == Visibility.Visible)
        {
            if (Settings.UseTemporary(TemporaryPath.Text) is { } error) { ShowError(error); return; }
            CloseOverlay();
            NotifyUser("已切换临时目录，默认设置不变");
            return;
        }

        if (AccountBox.SelectedItem is not AccountChoice choice || choice.Account is { Available: false })
        {
            ShowError("请选择可用的账号或「仅公开内容」。");
            return;
        }
        if (choice.Account is { IsSample: true } && (_edited?.TestKey == null ||
            _edited.Input?.Account != choice.Account || LinkBox.Text.Trim() != _edited.EditValue))
        {
            ShowError(_edited == null ? "请清空链接后点击「添加测试直播」。" :
                "请关闭此窗口，在「添加直播」中选择测试账号并添加新的测试直播。");
            return;
        }
        int start = Board.AllCount;
        if (_edited is { } card)
        {
            var lines = LinkInput.Lines(LinkBox.Text);
            if (lines.Length != 1 || !LinkInput.TryCreate(lines[0], out _))
            {
                ShowError("请填写一条有效的 HTTP 或 HTTPS 直播链接。");
                return;
            }
            Board.Edit(card, lines[0], choice.Account);
        }
        else if (Board.Add(LinkBox.Text, choice.Account) is { } message)
        {
            ShowError(message);
            return;
        }
        TaskPage.ShowAdded(_edited, start);
        CloseOverlay();
    }

    private void ShowError(string message)
    {
        Validation.Text = message;
        Validation.Visibility = Visibility.Visible;
    }

    private void CloseOverlay()
    {
        _simulationTarget = null;
        ResetSignals();
        ResetAccountDialog();
        ResetRecordingDialog();
        ClearPreview();
        ClearHistoryItems.ItemsSource = null;
        Overlay.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = true;
        LinkBox.Clear();
        TemporaryPath.Clear();
        _edited = null;
        if (_previousFocus is UIElement { IsVisible: true } focus) focus.Focus();
        _previousFocus = null;
    }

    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.OpenFolder(Settings.EffectiveDirectory))
            NotifyUser("当前保存目录无法打开，请重新选择一个可访问的本地目录。");
    }

    private void ChooseTemporary(object sender, RoutedEventArgs e) => ShowTemporary();

    private void PickTemporary(object sender, RoutedEventArgs e)
    {
        if (Dialogs.ChooseFolder(this, TemporaryPath.Text, "选择本次会话的保存位置") is { } path)
        {
            TemporaryPath.Text = path;
            Validation.Visibility = Visibility.Collapsed;
        }
    }

    private void RestoreDefault(object sender, RoutedEventArgs e) => Restore();
    private void Restore()
    {
        Settings.RestoreDefault();
        NotifyUser("已恢复默认保存目录");
    }

    private void HideToast()
    {
        _timer.Stop();
        Toast.Visibility = Visibility.Collapsed;
    }

    private void NotifyUser(string message)
    {
        _timer.Stop();
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        _timer.Start();
    }

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (_readyToClose) return;
        e.Cancel = true;
        if (_closing) return;
        if (!_exitConfirmed && Recordings.Stoppable is { Length: > 0 } targets)
        {
            if (Overlay.IsVisible) CloseOverlay();
            ShowStop(targets, true, true);
            return;
        }
        _closing = true;
        if (Overlay.IsVisible) CloseOverlay();
        IsEnabled = false;
        _timer.Stop();
        _expiry.Stop();
        Updates.Shutdown();
        Board.CancelAll();
        Recordings.CancelRecovery();
        // Return to the dispatcher before closing again, even if no process is active.
        await Dispatcher.Yield();
        await Task.WhenAll(Board.WaitForIdleAsync(), Recordings.Completion, Updates.Completion, _export, _sweep, Task.WhenAll(_checks.ToArray()));
        await Task.WhenAll(_signals.Values.Select(signal => signal.DisposeAsync().AsTask()));
        _signals.Clear();
        _library = null;
        Accounts.Dispose();
        _readyToClose = true;
        Close();
    }
}
