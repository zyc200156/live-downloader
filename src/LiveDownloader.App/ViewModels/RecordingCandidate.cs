using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

/// <summary>The target and quality are captured before the asynchronous preflight starts.</summary>
public sealed class RecordingCandidate(TaskCard card) : NotifyBase
{
    private RecordingOptions? _options;
    public TaskCard Card { get; } = card;
    public LinkInput Input { get; } = card.Input!;
    public StreamFormat Format { get; } = card.Selected!;
    public bool Current => Card.CanRecord && Card.Input == Input && ReferenceEquals(Card.Selected, Format);
    public RecordingOptions? Options
    {
        get => _options;
        internal set
        {
            if (!Set(ref _options, value)) return;
            Notify(nameof(Status));
            Notify(nameof(Failed));
        }
    }

    public bool Failed => Options is { CanStart: false };
    public string Status => Options switch
    {
        null => "正在复核…",
        { CanStart: true } => Format.Label,
        _ => "跳过 · " + Options.Explanation
    };
}
