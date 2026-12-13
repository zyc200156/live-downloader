using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.App.ViewModels;

/// <summary>The target and quality are captured before the asynchronous preflight starts.</summary>
public sealed class RecordingCandidate(TaskCard card) : NotifyBase
{
    private RecordingOptions? _options;
    private string _fileName = "";
    internal RecordingName Name { get; } = new();
    internal string RecordingTitle { get; private set; } = card.RecordingTitle;
    public string FileName => _fileName;

    internal void Preview(bool useRoomTitle, RecordingContainer container)
    {
        RecordingTitle = useRoomTitle && Card.RoomTitle is { } room ? room : Card.RecordingTitle;
        Set(ref _fileName, Failed ? "" : Name.Preview(RecordingTitle, container), nameof(FileName));
    }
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
