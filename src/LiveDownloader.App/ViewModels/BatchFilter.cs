using System.Globalization;
using LiveDownloader.Core;

namespace LiveDownloader.App.ViewModels;

public sealed record FilterChoice(double Value, string Label);

public sealed record FilterRow(TaskCard Card, StreamFormat Original, StreamFormat? Match, string Reason)
{
    public bool Matched => Match != null;
    public string Before => Original.Label;
    public string Result => Match?.Label ?? Reason;
}

/// <summary>Freeze the target set when the dialog opens. A preview never changes the live cards.</summary>
public sealed class BatchFilter : NotifyBase
{
    private readonly record struct Target(TaskCard Card, LinkInput Input, StreamFormat Original);
    private readonly Target[] _targets;
    private FilterChoice _height;
    private FilterChoice _rate;

    public BatchFilter(IReadOnlyList<TaskCard> cards)
    {
        _targets = cards.Where(c => c.CanRecord).Select(c => new Target(c, c.Input!, c.Selected!)).ToArray();
        var formats = _targets.SelectMany(target => target.Card.Formats).ToArray();
        Heights = Choices(Preferences.Heights.Select(h => (double)h)
            .Concat(formats.Select(f => (double)(f.Height ?? 0))), "p");
        Rates = Choices(formats.Select(f => f.DisplayFps ?? 0).Concat([60, 50, 30, 25, 24]), " fps");
        _height = Heights[0];
        _rate = Rates[0];
        Preview();
    }

    public IReadOnlyList<FilterChoice> Heights { get; }
    public IReadOnlyList<FilterChoice> Rates { get; }
    public FilterChoice Height
    {
        get => _height;
        set { if (value != null && Set(ref _height, value)) Preview(); }
    }
    public FilterChoice Rate
    {
        get => _rate;
        set { if (value != null && Set(ref _rate, value)) Preview(); }
    }
    public IReadOnlyList<FilterRow> Rows { get; private set; } = [];
    public int MatchedCount => Rows.Count(row => row.Matched);
    public string Summary => $"匹配 {MatchedCount} 路    ·    保留原画质 {Rows.Count - MatchedCount} 路";

    private static IReadOnlyList<FilterChoice> Choices(IEnumerable<double> values, string unit) =>
        [new(0, "不限"), .. values.Where(value => value > 0).Distinct().OrderDescending()
            .Select(value => new FilterChoice(value, value.ToString("0.##", CultureInfo.InvariantCulture) + unit))];

    private void Preview()
    {
        Rows = _targets.Select(target =>
        {
            var formats = target.Card.Formats;
            var sizes = formats.Where(f => Height.Value == 0 || f.Height == Height.Value).ToArray();
            var match = sizes.FirstOrDefault(f => Rate.Value == 0 || f.DisplayFps == Rate.Value);
            string reason = match != null ? "" : sizes.Length == 0
                ? $"无 {Height.Label}，保留原画质"
                : sizes.All(f => f.Fps == null) ? "帧率未知，保留原画质" : $"该档无 {Rate.Label}，保留原画质";
            return new FilterRow(target.Card, target.Original, match, reason);
        }).ToArray();
        Notify(nameof(Rows));
        Notify(nameof(MatchedCount));
        Notify(nameof(Summary));
    }

    public (int Applied, int Unmatched, int Skipped) Apply(TaskBoard board)
    {
        int applied = 0, unmatched = 0;
        for (int i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            var card = row.Card;
            if (!card.CanRecord || !board.Cards.Contains(card) || card.Input != _targets[i].Input ||
                !ReferenceEquals(card.Selected, row.Original)) continue;
            if (row.Match is { } match)
            {
                card.Selected = match;
                applied++;
            }
            else unmatched++;
            card.BatchNote = row.Reason;
        }
        return (applied, unmatched, Rows.Count - applied - unmatched);
    }
}
