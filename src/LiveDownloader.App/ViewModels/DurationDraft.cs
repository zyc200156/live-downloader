using System.Globalization;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

/// <summary>A blank component means zero. Only the explicit "until end" choice has no limit.</summary>
public sealed class DurationDraft : NotifyBase
{
    public const string Error = "请输入 1 秒至 99 小时 59 分 59 秒的时长。分和秒应为 0 至 59 的整数。";
    private bool _timed;
    private string _hours = "0";
    private string _minutes = "30";
    private string _seconds = "0";

    public bool Timed
    {
        get => _timed;
        set { if (Set(ref _timed, value)) Notify(nameof(UntilEnd)); }
    }

    public bool UntilEnd
    {
        get => !Timed;
        set { if (value) Timed = false; }
    }

    public string Hours { get => _hours; set => Set(ref _hours, value); }
    public string Minutes { get => _minutes; set => Set(ref _minutes, value); }
    public string Seconds { get => _seconds; set => Set(ref _seconds, value); }

    public void Reset(TimeSpan? limit)
    {
        Timed = limit.HasValue;
        (Hours, Minutes, Seconds) = Parts(limit);
    }

    public static (string Hours, string Minutes, string Seconds) Parts(TimeSpan? limit)
    {
        var time = limit ?? TimeSpan.FromMinutes(30);
        return (((int)time.TotalHours).ToString(CultureInfo.InvariantCulture),
            time.Minutes.ToString(CultureInfo.InvariantCulture), time.Seconds.ToString(CultureInfo.InvariantCulture));
    }

    public bool TryRead(out TimeSpan? limit) => TryRead(Timed, Hours, Minutes, Seconds, out limit);

    public static bool TryRead(bool timed, string hours, string minutes, string seconds, out TimeSpan? limit)
    {
        limit = null;
        if (!timed) return true;
        if (!Valid(hours, (int)RecordingRequest.MaxDuration.TotalHours, out int h) ||
            !Valid(minutes, 59, out int m) || !Valid(seconds, 59, out int s) || h + m + s == 0) return false;
        limit = new TimeSpan(h, m, s);
        return true;
    }

    private static bool Valid(string value, int max, out int number) =>
        int.TryParse(string.IsNullOrWhiteSpace(value) ? "0" : value.Trim(), NumberStyles.None,
            CultureInfo.InvariantCulture, out number) && number >= 0 && number <= max;
}
