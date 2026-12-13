using LiveDownloader.App.ViewModels;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class CoreChecks
{
    public static void Run(string root)
    {
        Inputs();
        Formats();
        States();
        Storage(root);
        RecordingNames(root);
    }

    private static void Inputs()
    {
        Assert.Equal(2, LinkInput.Lines("  https://live.example/a  \r\n\t \nhttps://live.example/b\r").Length,
            "trim and split links");
        foreach (string bad in new[]
        {
            "local", "file:///C:/a", @"C:\a", "data:text/plain,x", "--version", "https://a/\r\nx",
            "https://user:password@host.example/a", "http://", "https://a:0", "https://a/" + new string('x', 8192)
        })
            Assert.True(!LinkInput.TryCreate(bad, out _), "malformed URL accepted");
        LinkInput.TryCreate("https://EXAMPLE.test:443/Room?id=4#one", out var a);
        LinkInput.TryCreate("https://example.test/Room?id=4#two", out var b);
        LinkInput.TryCreate("https://example.test/room?id=4", out var c);
        Assert.Equal(a!.Key, b!.Key, "comparison ignores fragments");
        Assert.True(a.Key != c!.Key, "paths must be case-sensitive");
        Assert.Equal("example.test", a.ToString(), "query should not be displayed");
        Assert.Passed("URL validation, case, fragments and private parameters");
    }

    private static void Formats()
    {
        const string json = """
        {
          "title": "公开测试直播", "channel": "测试", "live_status":"is_live",
          "thumbnail":"https://img.example/cover.jpeg",
          "formats": [
            {"format_id":"stills", "ext":"mhtml", "url":"https://test.example/a"},
            {"format_id":"protected", "height":4320, "has_drm":true, "url":"https://test.example/b"},
            {"format_id":"bad", "url":"file:///C:/data"},
            {"format_id":"radio","vcodec":"none","acodec":"mp4a","protocol":"m3u8_native","url":"https://test.example/audio"},
            {"format_id":"video","vcodec":"avc1.64002a","acodec":"none","protocol":"m3u8_native",
             "width":1920,"height":1080,"fps":59.94,"url":"https://test.example/hd"},
            {"format_id":"lo","width":1280,"height":720,"fps":30,"url":"https://test.example/lo","tbr":1300},
            {"format_id":"lo2","width":1280,"height":720,"fps":30,"url":"https://test.example/lo2","tbr":2000},
            {"format_id":"missing","format_note":"超清","quality":3,"url":"https://test.example/unknown"}
          ]
        }
        """;
        var result = ProbeReader.Read(json, "", 0);
        Assert.Equal(ProbeState.Live, result.State, "status");
        Assert.Equal("img.example", result.Thumbnail?.Host, "thumbnail");
        Assert.Equal("公开测试直播", result.Title, "title");
        var formats = result.Formats!;
        Assert.Equal(3, formats.Count, "duplicate/DRM/storyboard/invalid exclusion");
        Assert.Equal("radio", formats[0].AudioId, "independent audio");
        Assert.Equal("1080p · 59.94 fps · H.264 · HLS", formats[0].Label, "fractional frame rate");
        Assert.True(formats[2].Label.Contains("超清 · 帧率未知"), "missing fps");
        Assert.Equal("lo2", StreamFormat.Preferred(formats, 720)?.VideoId, "prefer higher bitrate among mirrors");
        Assert.Equal(1080, StreamFormat.Preferred(formats, 2160)?.Height, "unavailable fallback");
        Assert.Equal(1080, StreamFormat.Preferred(formats, 0)?.Height, "highest");
        Assert.Passed("quality choices, playable formats, fallback and missing metadata");
    }

    private static void States()
    {
        foreach (var (json, state) in new (string, ProbeState)[]
        {
            ("""{"live_status":"is_upcoming"}""", ProbeState.Upcoming),
            ("""{"live_status":"was_live"}""", ProbeState.Ended),
            ("""{"live_status":"post_live"}""", ProbeState.Ended),
            ("""{"live_status":"not_live"}""", ProbeState.NotLive),
            ("""{"duration":240}""", ProbeState.NotLive),
            ("""{"is_live":true,"formats":[]}""", ProbeState.NoFormats),
            ("""{"is_live":true,"formats":[{"format_id":"video","url":"https://x.example","acodec":"none"}]}""", ProbeState.NoFormats),
            ("""{"availability":"subscriber_only"}""", ProbeState.LoginRequired),
            ("""{"_type":"playlist"}""", ProbeState.Invalid),
            ("""{"formats":[{"format_id":"v","url":"https://x.example"}]}""", ProbeState.Unknown),
            ("""{"title":"bad""", ProbeState.Failed),
            ("null", ProbeState.Failed)
        })
            Assert.Equal(state, ProbeReader.Read(json, "", 0).State, "metadata classification");

        foreach (var (message, state) in new (string, ProbeState)[]
        {
            ("ERROR: user is offline", ProbeState.Upcoming), ("This live event will begin in 4 hours", ProbeState.Upcoming),
            ("Please sign in", ProbeState.LoginRequired), ("Members-only", ProbeState.LoginRequired),
            ("HTTP Error 403: Forbidden", ProbeState.Failed), ("timed out", ProbeState.TimedOut),
            ("certificate verify failed", ProbeState.Failed), ("HTTP Error 404", ProbeState.Failed)
        })
        {
            var error = ProbeReader.Read("", message + " https://example.test/a?token=PRIVATE", 1);
            Assert.Equal(state, error.State, "diagnostic classification");
            Assert.True(!error.Message.Contains("PRIVATE") && !error.Message.Contains("://"), "raw error leaked");
        }
        var safe = ProbeReader.Read("""{"title":"https://example.test/?token=SECRET","channel":"Cookie: example"}""", "", 0);
        Assert.True(safe.Title == null && safe.Channel == null, "untrusted metadata echoed");
        Assert.Passed("live, upcoming, VOD, login, no formats, error mapping and redaction");
    }

    private static void RecordingNames(string root)
    {
        var legacy = Path.Combine(root, "legacy-settings.json");
        File.WriteAllText(legacy, System.Text.Json.JsonSerializer.Serialize(new
        {
            DirectoryPath = root, DefaultHeight = 720, DefaultContainer = 1, RecordingLimit = 2, RetryOnDisconnect = false
        }));
        Assert.Equal(new Preferences(root, 720, RecordingContainer.Mp4, 2, false),
            new PreferenceStore(legacy).Load(out _), "upgrade retains settings and does not opt in");
        foreach (string? invalid in new[] { null, "", " .", "<>:/\\?*|", "token=demo", "https://example.test/",
            "SessionID=test", "Cookie: test", "SESSDATA=example", @"C:\data" })
            Assert.True(RecordingName.RoomTitle(invalid) == null, "unusable or sensitive title");
        var identity = new RecordingName();
        string preview = identity.Preview("../演出:秋季<一>?\t 🎵", RecordingContainer.Mkv);
        Assert.True(preview.Contains("演出秋季一 🎵") && preview == Path.GetFileName(preview) &&
            preview.IndexOfAny(Path.GetInvalidFileNameChars()) == -1, "safe basename");
        string emoji = new string('声', 47) + "🎵第2场";
        string mkv = identity.Preview(emoji, RecordingContainer.Mkv);
        Assert.True(!mkv.Any(char.IsSurrogate) && mkv.Length < 80 &&
            Path.ChangeExtension(mkv, ".mp4") == identity.Preview(emoji, RecordingContainer.Mp4) &&
            new RecordingName().Preview(emoji, RecordingContainer.Mkv) != mkv,
            "short Unicode name, unique suffix and stable extension change");
        Assert.Passed("legacy naming preference, secret and path rejection, Unicode truncation and same-title uniqueness");
    }

    private static void Storage(string root)
    {
        string file = Path.Combine(root, "sub", "preferences.json");
        string first = Directory.CreateDirectory(Path.Combine(root, "默认 路径")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(root, "临时")).FullName;
        var store = new PreferenceStore(file);
        var vm = new SettingsViewModel(store)
        {
            DirectoryDraft = first,
            QualityDraft = new QualityChoice(1080)
        };
        Assert.True(vm.HasChanges && vm.Save() == null && !vm.HasChanges, "save changes");
        Assert.True(vm.UseTemporary(second) == null, "temporary folder");
        Assert.Equal(second, vm.EffectiveDirectory, "temporary priority");
        Assert.True(vm.UseTemporary(first) != null, "identical override rejected");
        Assert.True(vm.UseTemporary(Path.Combine(root, "missing")) != null, "invalid override rejected");
        Assert.Equal(second, vm.EffectiveDirectory, "invalid folder kept current choice");
        var fresh = new SettingsViewModel(store);
        Assert.True(!fresh.HasTemporary, "temporary directory persisted");
        Assert.Equal(first, fresh.EffectiveDirectory, "saved default lost");
        Assert.Equal(1080, fresh.DefaultHeight, "saved quality lost");
        vm.RestoreDefault();
        Assert.Equal(first, vm.EffectiveDirectory, "manual restore");
        Assert.True(!store.TrySave(new(first, 999), out _), "unknown quality was saved");
        Assert.True(!store.TrySave(new(Path.Combine(root, "missing"), 720), out _), "bad directory was saved");
        Assert.Equal(new Preferences(first, 1080), store.Load(out _), "overwrote valid defaults");
        Assert.True(!Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.tmp").Any(), "temporary file leaked");
        Directory.Delete(first);
        var missing = store.Load(out var warning);
        Assert.True(warning != null && missing.DefaultHeight == 1080 && missing.DirectoryPath != first, "directory recovery");
        File.WriteAllText(file, "{broken");
        var reset = store.Load(out warning);
        Assert.True(warning != null && reset.DefaultHeight == 0 && File.ReadAllText(file) == "{broken", "corrupt recovery");
        Assert.Passed("saved defaults, session override, restart and recovery");
    }
}
