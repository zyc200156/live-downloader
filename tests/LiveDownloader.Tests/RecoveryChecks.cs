using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class RecoveryChecks
{
    public static async Task RunAsync(string root, RecordingOrigin origin, FragmentRecovery recovery,
        RecordingResult mkv, RecordingResult mp4)
    {
        string profile = Path.Combine(root, "重启记录");
        string destination = Directory.CreateDirectory(Path.Combine(root, "恢复目录 recovery")).FullName;
        var store = new HistoryStore(profile);
        var log = new SessionLog();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        foreach (var entry in new[] { mkv, mp4 })
        {
            bool movie = entry == mp4;
            string part = Path.Combine(root, $"Live-{entry.Id:N}.part{Path.GetExtension(entry.FilePath)}");
            byte[] bytes = await File.ReadAllBytesAsync(entry.FilePath!);
            // Stop immediately before a new cluster or fragment, without the final index/trailer.
            int cut = movie ? bytes.AsSpan().LastIndexOf("moof"u8) - 4 :
                bytes.AsSpan(0, bytes.Length * 3 / 4).LastIndexOf(new byte[] { 0x1f, 0x43, 0xb6, 0x75 });
            Assert.True(cut > 0, "test fixture has a second fragment");
            await File.WriteAllBytesAsync(part, bytes[..cut]);
            var interrupted = entry with { FilePath = part, Outcome = RecordingOutcome.Interrupted,
                Duration = TimeSpan.Zero, Bytes = 0, Message = "上次录制未收尾" };
            using (var marker = new RecordingJournal(profile))
            {
                marker.Begin(interrupted);
                var other = store.Load();
                Assert.True(!other.Incomplete && other.Entries.All(x => x.Id != entry.Id), "active marker skipped");
            }

            var stale = store.Load().Entries.Single(x => x.Id == entry.Id);
            Assert.True(stale.Recoverable && !stale.Playable && stale.Bytes == cut, "interrupted entry found");
            var restored = await recovery.RecoverAsync(stale, destination, log.ForTask(), timeout.Token);
            var copy = restored.Recording ?? throw new InvalidOperationException(restored.Message);
            Assert.True(copy.Playable && copy.Outcome == RecordingOutcome.Recovered && copy.Duration > TimeSpan.Zero &&
                Path.GetDirectoryName(copy.FilePath) == destination && copy.FilePath!.EndsWith(".mkv"), "recovered copy");
            Assert.True(File.Exists(copy.FilePath), "recovered file exists");
            Assert.True((await File.ReadAllBytesAsync(part)).SequenceEqual(bytes[..cut]), "preserve source byte for byte");
            Assert.True(store.TryAdd(copy) && store.Load().Entries.Any(x => x.Id == copy.Id && x.Playable),
                "history retains recovered output");
            Assert.True(store.TryClear(stale) && store.TryClear(copy) && store.Load().Entries.Count == 0,
                "remove only the interrupted and recovered history");
            await origin.DecodeAsync(copy.FilePath!);
            Assert.True((await File.ReadAllBytesAsync(part)).SequenceEqual(bytes[..cut]),
                "clearing history retains the original fragment and playable copy");
        }
        LogChecks.AssertPrivate(string.Join('\n', log.Snapshot().Lines));
        Assert.Passed("stale and active checkpoints, truncated MKV and fragmented MP4 recovery, full decode, sources unchanged");

        foreach (bool preview in new[] { false, true })
        {
            var finalEntry = mkv with { Id = Guid.NewGuid(), Outcome = RecordingOutcome.Interrupted,
                NameTime = preview ? mkv.Started.AddMinutes(-3) : null };
            string pending = Path.Combine(root, $"Live-{finalEntry.Id:N}.part.mkv");
            string completed = Recorder.FinalPath(pending, finalEntry.NameTime ?? finalEntry.Started,
                finalEntry.Title, finalEntry.Id);
            using (var journal = new RecordingJournal(profile))
            {
                journal.Begin(finalEntry with { FilePath = pending });
                File.Copy(mkv.FilePath!, completed);
            }
            var found = store.Load().Entries.Single(item => item.Id == finalEntry.Id);
            Assert.True(found.Playable && found.FilePath == completed && !found.Recoverable, "verified rename survives crash");
            Assert.True(store.TryAdd(found) && store.Load().Entries.Count(item => item.Id == found.Id) == 1,
                "history and pending record do not cause duplicate rows");
            Assert.True(store.TryClear(found) && store.Load().Entries.Count == 0 &&
                !Directory.EnumerateFiles(profile).Any(), "no duplicate pending checkpoint returns at restart");
            await origin.DecodeAsync(completed);
        }
        Assert.Passed("legacy and preview filenames survive a crash after final rename, checkpoint deduplication");
        Assert.Passed("clearing MKV, MP4 and recovered history preserves fragments and fully decodable media");

        var invalid = mkv with { Id = Guid.NewGuid(), Outcome = RecordingOutcome.Interrupted };
        string badPath = Path.Combine(root, $"Live-{invalid.Id:N}.part.mkv");
        await File.WriteAllTextAsync(badPath, "invalid test sample");
        Assert.True(!invalid.Recoverable, "not an app-generated partial");
        invalid = invalid with { FilePath = badPath };
        var broken = await recovery.RecoverAsync(invalid, destination, log.ForTask(), timeout.Token);
        var stopped = await recovery.RecoverAsync(invalid, destination, log.ForTask(), new CancellationToken(true));
        var absent = await recovery.RecoverAsync(invalid with { FilePath = null }, destination, log.ForTask(), timeout.Token);
        Assert.True(broken.Recording == null && stopped.Message.Contains("取消") && absent.Recording == null &&
            Directory.GetFiles(destination).Length == 2 && await File.ReadAllTextAsync(badPath) == "invalid test sample",
            "missing, invalid or cancelled inputs cannot create a new output");
        await File.WriteAllBytesAsync(badPath, []);
        var empty = await recovery.RecoverAsync(invalid, destination, log.ForTask(), timeout.Token);
        Assert.True(empty.Recording == null && empty.Message.Contains("为空"), "empty file");
        var disk = new IOException("space", unchecked((int)0x80070070));
        Assert.True(RecordingErrors.Describe(disk).Contains("空间不足"), "Win32 disk full");
        using var reader = new StreamReader(new MemoryStream("No space left on device\nPermission denied"u8.ToArray()));
        Assert.True((await MediaTools.ReadDiagnosticAsync(reader, log.ForTask())).Contains("空间不足"),
            "FFmpeg ENOSPC is preserved");
        Assert.Passed("unusable fragment, recovery cancellation, disk-full diagnostics and no staging files");
    }
}
