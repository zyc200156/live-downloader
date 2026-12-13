using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.Views;

public partial class RecordingPanel : UserControl
{
    private string _folder = "";
    private RecordingCandidate[] _candidates = [];
    private RecordingContainer Container => Mp4.IsChecked == true ? RecordingContainer.Mp4 : RecordingContainer.Mkv;

    public RecordingPanel()
    {
        InitializeComponent();
        Mkv.Checked += UpdatePreview;
        Mp4.Checked += UpdatePreview;
        RoomTitle.Checked += UpdatePreview;
        RoomTitle.Unchecked += UpdatePreview;
    }

    internal void Clear()
    {
        _candidates = [];
        BatchItems.ItemsSource = null;
        DataContext = null;
        NamePreview.Text = "";
        RoomTitle.IsChecked = false;
    }

    private void UpdatePreview(object? sender = null, RoutedEventArgs? e = null)
    {
        if (_candidates.Length == 0) return;
        foreach (var candidate in _candidates) candidate.Preview(RoomTitle.IsChecked == true, Container);
        NamePreview.Text = SingleSummary.Visibility == Visibility.Visible ? _candidates[0].FileName : "";
    }

    public void Reset(RecordingCandidate[] candidates, int waiting, string folder, bool batch,
        bool useRoomTitle = false)
    {
        _candidates = candidates;
        DataContext = candidates[0].Card;
        SingleSummary.Visibility = batch ? Visibility.Collapsed : Visibility.Visible;
        BatchSummary.Visibility = batch ? Visibility.Visible : Visibility.Collapsed;
        BatchItems.ItemsSource = batch ? candidates : null;
        BatchHint.Text = waiting == 0 ? $"本次复核 {candidates.Length} 路，统一设置起点、时长和格式。" :
            $"按列表顺序复核前 {candidates.Length} 路，另有 {waiting} 路保留待录制，不会自动开录。";
        _folder = folder;
        PathLabel.Text = folder;
        PathLabel.ToolTip = folder;
        Current.IsChecked = UntilEnd.IsChecked = Mkv.IsChecked = true;
        Beginning.IsEnabled = Mp4.IsEnabled = false;
        Hours.Text = Seconds.Text = "0";
        Minutes.Text = "30";
        Explanation.Text = "正在复核直播状态、画质和可回看范围…";
        Compatibility.Text = "";
        var authorized = candidates.Where(c => c.Card.IsAuthorizedRecording).ToArray();
        NamingOptions.Visibility = authorized.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RoomTitle.IsEnabled = authorized.Any(c => c.Card.RoomTitle != null);
        RoomTitle.IsChecked = useRoomTitle && RoomTitle.IsEnabled;
        NameHint.Text = !RoomTitle.IsEnabled ? "未取得可用标题，授权录像使用任务编号。" :
            authorized.Any(c => c.Card.RoomTitle == null) ? "标题会写入文件名和历史。缺少标题的任务使用编号。" :
            "勾选后标题会写入文件名和历史。可在偏好设置中默认开启。";
        UpdatePreview();
    }

    public void SetOptions(RecordingCandidate[] candidates, RecordingContainer preferred, bool batch)
    {
        var valid = candidates.Where(c => c.Options?.CanStart == true).Select(c => c.Options!).ToArray();
        Beginning.IsEnabled = valid.Length > 0 && valid.All(o => o.CanRewind);
        Mp4.IsEnabled = valid.Length > 0 && valid.All(o => o.CanUseMp4);
        if (Mp4.IsEnabled && preferred == RecordingContainer.Mp4) Mp4.IsChecked = true;
        Explanation.Text = !batch ? candidates[0].Options!.Explanation :
            valid.Length == 0 ? "本次没有可录制的任务，请重新解析。" :
            Beginning.IsEnabled ? "本次开录的任务均可从头开始。" : "部分任务无法确认开播片段，只能统一从当前开始。";
        UpdatePreview();
        Compatibility.Text = valid.Length == 0 || Mp4.IsEnabled ? "" : "无法确认 MP4 兼容性，请使用 MKV。";
    }

    public RecordingRequest? CreateRequest(RecordingCandidate candidate, out string? error)
    {
        error = null;
        if (candidate.Options is not { CanStart: true } options || !candidate.Current)
        {
            error = "直播状态已变化，请重新解析。";
            return null;
        }
        if (!Preferences.IsLocalDirectory(_folder))
        {
            error = "保存目录不可用，请重新选择。";
            return null;
        }
        TimeSpan? length = null;
        if (Timed.IsChecked == true)
        {
            if (!Valid(Hours.Text, 99, out var h) || !Valid(Minutes.Text, 59, out var m) ||
                !Valid(Seconds.Text, 59, out var s) || h + m + s == 0)
            {
                error = "请输入 1 秒至 99 小时 59 分 59 秒的时长。分和秒应为 0 至 59 的整数。";
                return null;
            }
            length = new TimeSpan(h, m, s);
        }
        bool rewind = Beginning.IsChecked == true;
        return new(candidate.Input, candidate.RecordingTitle, candidate.Format, _folder, Container,
            rewind ? StartPoint.Beginning : StartPoint.Current, length, rewind ? options.BeginningId : null)
            { Name = candidate.Name };
    }

    private static bool Valid(string value, int max, out int number) =>
        int.TryParse(value.Trim().Length == 0 ? "0" : value.Trim(), NumberStyles.None,
            CultureInfo.InvariantCulture, out number) && number >= 0 && number <= max;
}
