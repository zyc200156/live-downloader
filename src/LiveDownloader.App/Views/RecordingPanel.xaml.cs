using System.Globalization;
using System.Windows.Controls;
using LiveDownloader.App.ViewModels;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.Views;

public partial class RecordingPanel : UserControl
{
    private RecordingOptions? _options;
    private string _folder = "";

    public RecordingPanel() => InitializeComponent();

    public void Reset(TaskCard card, string folder)
    {
        DataContext = card;
        _options = null;
        _folder = folder;
        PathLabel.Text = folder;
        PathLabel.ToolTip = folder;
        Current.IsChecked = UntilEnd.IsChecked = Mkv.IsChecked = true;
        Beginning.IsEnabled = Mp4.IsEnabled = false;
        Hours.Text = Seconds.Text = "0";
        Minutes.Text = "30";
        Explanation.Text = "正在复核直播状态、画质和可回看范围…";
        Compatibility.Text = "";
    }

    public void SetOptions(RecordingOptions options, RecordingContainer preferred)
    {
        _options = options;
        Beginning.IsEnabled = options.CanRewind;
        Mp4.IsEnabled = options.CanUseMp4;
        if (options.CanUseMp4 && preferred == RecordingContainer.Mp4) Mp4.IsChecked = true;
        Explanation.Text = options.Explanation;
        Compatibility.Text = !options.CanStart || options.CanUseMp4 ? "" : "无法确认 MP4 兼容性，请使用 MKV。";
    }

    public RecordingRequest? CreateRequest(TaskCard card, out string? error)
    {
        error = null;
        if (_options?.CanStart != true || !card.CanRecord)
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
        return new(card.Input!, card.Title, card.Selected!, _folder,
            Mp4.IsChecked == true ? RecordingContainer.Mp4 : RecordingContainer.Mkv,
            rewind ? StartPoint.Beginning : StartPoint.Current, length, rewind ? _options.BeginningId : null);
    }

    private static bool Valid(string value, int max, out int number) =>
        int.TryParse(value.Trim().Length == 0 ? "0" : value.Trim(), NumberStyles.None,
            CultureInfo.InvariantCulture, out number) && number >= 0 && number <= max;
}
