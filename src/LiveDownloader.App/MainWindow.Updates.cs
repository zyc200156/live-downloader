using System.Windows;
using LiveDownloader.App.ViewModels;

namespace LiveDownloader.App;

public partial class MainWindow
{
    public ParserUpdateViewModel Updates { get; }

    private bool BusyForUpdate() => Board.HasBusy || Recordings.Busy || _checks.Count != 0 ||
        _openingSignals != null || (Overlay.IsVisible && (LinkPanel.IsVisible || RecordPanel.IsVisible));

    private void InitializeUpdates(bool verifyLocal)
    {
        SettingsPage.UpdateRequested += ShowUpdates;
        Updates.Changed += OnUpdateChanged;
        _expiry.Tick += (_, _) =>
        {
            if (UpdatePanel.IsVisible) Updates.RefreshBusy();
        };
        if (verifyLocal) Loaded += (_, _) => Updates.Initialize();
    }

    private void BannerAction(object sender, RoutedEventArgs e) => ShowUpdates();

    private void ShowUpdates()
    {
        if (_closing || Overlay.IsVisible) return;
        if (Updates.Waiting) { Updates.CancelWait(); return; }
        DialogTitle.Text = "yt-dlp 更新";
        OpenOverlay(UpdatePanel);
        ShortcutHint.Visibility = Visibility.Hidden;
        if (Updates.Phase == UpdatePhase.Available) Updates.RefreshBusy();
        else if (!Updates.Installing && !Updates.Checking) Updates.Check();
        SetUpdateButtons();
        ConfirmButton.Focus();
    }

    private void OnUpdateChanged()
    {
        if (UpdatePanel.IsVisible) SetUpdateButtons();
        else if (!Overlay.IsVisible && Updates.Phase is UpdatePhase.Done or UpdatePhase.Current or
            UpdatePhase.Failed or UpdatePhase.Idle or UpdatePhase.Available)
            NotifyUser($"yt-dlp  ·  {Updates.Status}");
    }

    private void SetUpdateButtons()
    {
        ConfirmButton.Content = Updates.ConfirmText;
        CancelButton.Visibility = Updates.CanDefer ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = Updates.Failed ? "关闭" : "稍后再说";
    }

    private void ConfirmUpdate()
    {
        if (Updates.Phase == UpdatePhase.Failed) { Updates.Check(); return; }
        if (Updates.Phase == UpdatePhase.Available)
        {
            Updates.Apply();
            if (!Updates.Waiting) return;
        }
        else if (Updates.Waiting) Updates.CancelWait();
        CloseOverlay();
    }
}
