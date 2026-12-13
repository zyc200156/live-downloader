using System.Text;
using LiveDownloader.App;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class AccountChecks
{
    internal const string FileHeader = "# Netscape HTTP Cookie File\n";
    internal const string Dummy = "synthetic-only-secret-927";
    internal const string SiteRow = ".youtube.com\tTRUE\t/\tFALSE\t0\tFakeKey\t" + Dummy + "\n";

    public static async Task RunAsync(string root, string? tools, string? parser)
    {
        Validate();
        CheckImports(root);
        FileImportChecks.Run(root);
        CheckDirectSessions(root);
        var folder = Path.Combine(root, "账号 测试", "profile");
        var source = Path.Combine(root, "虚构授权.txt");
        string content = FileHeader + SiteRow;
        File.WriteAllText(source, content);
        using var store = new AccountStore(folder, new WindowsAccountProtection());
        store.Load();
        Assert.True(!store.HasWarning && !Directory.Exists(folder), "new profile should be empty");
        var first = store.Import(AccountSite.YouTube, source, false);
        Assert.True(first.Available && !first.Remembered && !Directory.Exists(folder), "session has no saved jar");
        var mismatch = Link("https://live.bilibili.com/1").WithAccount(first);
        Assert.True(mismatch.AuthorizationError != null, "other platform");
        Assert.Equal(ProbeState.LoginRequired, (await new YtDlpProbe("nonexistent.exe").InspectAsync(mismatch, default)).State,
            "mismatch is rejected even before touching the parser");
        Reject(() => store.Import(AccountSite.Bilibili, source, true));
        var saved = store.Import(AccountSite.YouTube, source, true, first);
        Assert.True(first.Revoked && saved.Number == first.Number && saved.Remembered, "replace in place");
        string file = Directory.GetFiles(folder, "*.bin").Single();
        Assert.True(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(Dummy), "encrypted account");
        using var second = new AccountStore(folder, new WindowsAccountProtection());
        second.Load();
        var stale = second.Items.Single();
        Assert.True(stale.Remembered && stale.Read() != null && stale.Number == first.Number, "current user reload");
        using (var transfer = AccountTransfer.Begin(saved))
        {
            var temporary = Path.Combine(transfer.Folder, AccountTransfer.FileName);
            Assert.True(File.ReadAllText(temporary).Contains(Dummy), "private normalized copy");
            second.CleanTransfers();
            Assert.True(second.CleanupPending && !second.HasWarning && File.Exists(temporary),
                "a second process cannot clear a live transfer");
        }
        second.CleanTransfers();
        Assert.True(!second.CleanupPending, "stop checking when the other owner finishes");
        EmptyTransfers(store);
        var held = AccountTransfer.Begin(saved);
        using (File.Open(Path.Combine(held.Folder, "session.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            held.Dispose();
            Assert.True(store.HasWarning && Directory.Exists(held.Folder), "failure to remove jar raises a warning");
        }
        using (var restarted = new AccountStore(folder, new WindowsAccountProtection()))
        {
            restarted.Load();
            Assert.True(!restarted.HasWarning && !Directory.Exists(held.Folder), "restart removes unlocked jar");
        }
        Assert.Passed("locked private copy reported, cleaned on restart without affecting another live transfer");
        var newer = store.Import(AccountSite.YouTube, source, true, saved);
        Assert.True(saved.Revoked && stale.Read() == null && stale.Revoked, "replaced account invalidates both views");
        Reject(() => second.Remove(stale));
        Assert.True(newer.Read() != null, "stale copy cannot remove replacement");
        second.Load();
        var other = second.Items.Single();
        var session = store.Import(AccountSite.YouTube, source, false, newer);
        Assert.True(!File.Exists(file) && other.Read() == null, "turning off remember deletes saved state");
        store.Load();
        Assert.True(session.Revoked && !store.Items.Any(), "session not restored");
        var expired = store.CreateSample(DateTimeOffset.UtcNow.AddMinutes(-1), true);
        Assert.True(expired.Expired && expired.Read() == null, "expired sample cannot be used");
        store.Load();
        Assert.True(store.Items.Single().Expired, "expiry survives restart");
        store.Remove(store.Items.Single());
        var broken = Path.Combine(folder, $"{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(broken, [0, 1, 2, 3]);
        var residue = Path.Combine(store.TransferDirectory, Guid.NewGuid().ToString("N"));
        PrivateFiles.EnsureFolder(residue);
        File.WriteAllText(Path.Combine(residue, "in-use"), "");
        File.WriteAllText(Path.Combine(residue, "session.txt"), "abandoned");
        store.Load();
        Assert.True(store.HasWarning && !store.Items.Any() && File.Exists(broken) && !Directory.Exists(residue),
            "ignore unreadable encrypted data and clean orphaned transfer only");
        File.Delete(broken);
        store.Load();
        Assert.True(!store.HasWarning && File.ReadAllText(source) == content, "original file remains intact");
        Assert.Passed("session, Windows protection, reload, rotation, stale windows, expiry, orphan cleanup, original retained");
        if (tools != null && parser != null) await LiveAsync(root, tools, parser, store);
    }

    internal const string JsonFile = """
        [{"domain":".bilibili.com","path":"/","name":"Demo","value":"sample-only","hostOnly":false,
          "secure":true,"expirationDate":4102444800.99,"session":false},
         {"domain":"live.bilibili.com","path":"/room","name":"Local","value":"only-here","hostOnly":true,"session":true}]
        """;

    private static void CheckDirectSessions(string root)
    {
        string directory = Path.Combine(root, "direct sessions");
        using var store = new AccountStore(directory, new WindowsAccountProtection());
        const string value = Dummy + "%2Ctest*1%2F";
        foreach (var invalid in new[] { "", "abc", Dummy + "\n", Dummy + "; other=abc", "Cookie: " + Dummy,
            "SESSDATA=SESSDATA=" + Dummy, "https://example.test/login", new string('x', 4097) })
            Reject(() => AccountImport.FromBilibiliSession(invalid));

        var import = AccountImport.FromBilibiliSession("SESSDATA=" + value);
        Reject(() => store.Import(import, true));
        var live = store.Import(import, false);
        var room = new Uri("https://live.bilibili.com/123");
        Assert.True(live.Direct && live.Available && !live.Remembered && live.Accepts(room) &&
            !live.Accepts(new Uri("https://www.bilibili.com/123")) && !Directory.Exists(directory),
            "direct live authorization is never remembered");
        string? Header(string url) => live.Read()!.ForRequest(room, new Uri(url));
        Assert.Equal("SESSDATA=" + value, Header("https://api.live.bilibili.com/room")!, "chosen value stays encoded");
        foreach (var other in new[] { "http://live.bilibili.com/123", "https://live.bilibili.com:444/123",
            "https://bilibili.com/", "https://live.bilibili.com.example.test/", "https://other.live.bilibili.com/",
            "https://www.youtube.com/", "https://cdn.example.test/" })
            Assert.True(Header(other) == null, "session scope");
        using (var transfer = AccountTransfer.Begin(live))
        {
            var text = File.ReadAllText(Path.Combine(transfer.Folder, AccountTransfer.FileName));
            Assert.True(text.Contains("api.live.bilibili.com\tFALSE\t/\tTRUE\t0\tSESSDATA\t" + value) &&
                !text.Contains("\n.bilibili.com"), "transient authorization scoped to live hosts");
        }
        EmptyTransfers(store);
        Assert.Passed("direct session format, live host scope, no persistent file, parser handoff and cleanup");

        var idle = store.Import(AccountImport.FromText(FileHeader + SiteRow), false);
        var saved = store.Import(AccountImport.FromText(FileHeader + SiteRow), true);
        var sample = store.CreateSample(DateTimeOffset.UtcNow.AddMinutes(5), false);
        long past = Environment.TickCount64 - (AccountStore.IdleMinutes + 1) * 60_000L;
        live.LastUse = idle.LastUse = saved.LastUse = sample.LastUse = past;
        Assert.Equal(1, store.SignOutIdle(a => a == live), "idle sign-out while another session is busy");
        Assert.True(idle.Revoked && idle.Read() == null && live.Available && saved.Available && sample.Available,
            "busy, saved and sample accounts remain");
        Assert.Equal(0, store.SignOutIdle(_ => false), "full idle period starts after activity");
        live.LastUse = past;
        Assert.Equal(1, store.SignOutIdle(_ => false), "direct authorization expires once idle");
        Assert.True(live.Revoked && live.Read() == null && !store.Items.Contains(live), "expired session removed");
        store.Load();
        var existing = store.Items.Single();
        Reject(() => store.Import(import, false, existing));
        var replacement = store.Import(AccountImport.FromText(JsonFile), true);
        store.Import(AccountImport.FromBilibiliSession(value), false, replacement);
        store.Load();
        Assert.True(store.Items.Single().Number == existing.Number, "switch to session removes previous encrypted copy");
        Assert.Passed("idle sign-out, busy lease, remembered opt-in, rotation and restart");
    }

    private static void CheckImports(string root)
    {
        var path = Path.Combine(root, "虚构授权.JSON");
        File.WriteAllText(path, JsonFile, Encoding.UTF8);
        var preview = AccountImport.FromFile(path);
        Assert.True(preview.Site == AccountSite.Bilibili && preview.Platform == "哔哩哔哩", "JSON detection");
        var folder = Path.Combine(root, "授权预览", "profile");
        using var store = new AccountStore(folder, new WindowsAccountProtection());
        Assert.True(!Directory.Exists(folder), "preview cannot persist data");
        File.WriteAllText(path, "replaced before confirmation");
        var account = store.Import(preview, true);
        store.Load();
        var saved = store.Items.Single();
        var link = new Uri("https://live.bilibili.com/room/1");
        var jar = saved.Read()!;
        Assert.True(saved.Site == AccountSite.Bilibili && saved.Number == account.Number &&
            jar.ForRequest(link, link) == "Local=only-here; Demo=sample-only" &&
            jar.ForRequest(link, new Uri("https://x.live.bilibili.com/room")) == "Demo=sample-only" &&
            jar.ForRequest(link, new Uri("https://live.bilibili.com/room2")) == "Demo=sample-only" &&
            jar.ForRequest(link, new Uri("http://live.bilibili.com/room")) == null &&
            jar.ForRequest(link, new Uri("https://www.youtube.com/")) == null, "snapshot and exact scope after restart");
        Assert.True(Encoding.UTF8.GetString(jar.Export(true)).Contains("\tTRUE\t4102444800\t"), "fractional Unix expiry");
        var other = AccountImport.FromText(FileHeader + SiteRow);
        Assert.True(other.Site == AccountSite.YouTube, "Netscape detection");
        Reject(() => store.Import(other, true, saved));
        Assert.True(saved.Available && saved.Read() != null, "cannot replace across platforms");
        Assert.True(AccountImport.FromText("{\"cookies\":" + JsonFile + "}").Site == AccountSite.Bilibili, "wrapped JSON");
        foreach (string invalid in new[]
        {
            "", "  ", "[]", "{}", "Cookie: a=b", "[] trailing", "[null]", "[{}]", "sample-only", new string('a', 262145),
            JsonFile.Replace("live.bilibili.com", "youtube.com"), JsonFile.Replace(".bilibili.com", ".bilibili.com.invalid"),
            JsonFile.Replace("\"Demo\"", "\"Demo\\tname\""), JsonFile.Replace("\"Demo\"", "\"__Host-Demo\""),
            JsonFile.Replace("only-here", "x\\nbad"), JsonFile.Replace("\"path\"", "\"missing\""),
            JsonFile.Replace("4102444800.99", "1e999"), JsonFile.Replace("4102444800.99", "-2"),
            JsonFile.Replace("\"session\":false", "\"session\":true"), JsonFile.Replace("\"session\":true", "\"session\":false"),
            JsonFile.Replace("\"secure\":true", "\"partitionKey\":{}"),
            JsonFile.Replace("\"secure\":true", "\"hostOnly\":true"),
            JsonFile.Replace("\"secure\":true", "\"partitioned\":true"),
            JsonFile.Replace("only-here", "\\uD800"), FileHeader + SiteRow + SiteRow.Replace("youtube.com", "bilibili.com"),
            FileHeader + SiteRow.Replace("youtube.com", "127.0.0.1"),
            """[{"domain":".youtube.com","name":"Expired","path":"/","value":"abc","expirationDate":0}]"""
        })
        {
            try { _ = AccountImport.FromText(invalid); }
            catch (InvalidDataException ex)
            {
                Assert.True(!ex.Message.Contains("sample-only") && !ex.Message.Contains(Dummy), "sanitized import errors");
                continue;
            }
            throw new InvalidOperationException("accepted invalid authorization structure");
        }
        store.Remove(saved);
        Assert.Passed("TXT and JSON detection, snapshot confirmation, field checks, encrypted reload and site isolation");
    }

    private static void Validate()
    {
        static SiteCookies Read(string content) =>
            SiteCookies.Parse(AccountSite.YouTube, Encoding.UTF8.GetBytes(FileHeader + content));
        foreach (var invalid in new[] { "", "bad", SiteRow + SiteRow, SiteRow.Replace("youtube.com", "notyoutube.com"),
            SiteRow.Replace("youtube.com", "youtube.com.invalid"), SiteRow + SiteRow.Replace("youtube.com", "bilibili.com"),
            SiteRow.Replace("/", "invalid"), SiteRow.Replace("FakeKey", "__Host-Key"),
            SiteRow.Replace(Dummy, "x;name=y"), SiteRow.Replace("\t0\t", "\t-1\t"), SiteRow + "broken\n" })
            Reject(() => Read(invalid));
        Reject(() => SiteCookies.Parse(AccountSite.YouTube, new byte[SiteCookies.MaxBytes + 1]));
        Reject(() => SiteCookies.Parse(AccountSite.YouTube, [0xff, 0xff]));
        const string fixture = """
            {"availability":"subscriber_only","live_status":"is_live","title":"private-title",
             "thumbnail":"https://example.test/private","channel":"private-channel","formats":[
             {"format_id":"1","format_note":"private-note","height":720,"vcodec":"avc1","acodec":"aac",
              "http_headers":{"User-Agent":"private-value"},"protocol":"m3u8","url":"https://example.test/sample.m3u8"}]}
            """;
        Assert.Equal(ProbeState.LoginRequired, ProbeReader.Read(fixture, "", 0).State, "public mode cannot select member media");
        var signed = ProbeReader.Read(fixture, "", 0, true);
        Assert.True(signed.State == ProbeState.Live && signed.Title == null && signed.Channel == null &&
            signed.Thumbnail == null && signed.Formats!.Single().Quality == "" &&
            signed.Formats!.Single().Sources!.Video.UserAgent == null, "authorized playback without metadata leaks");
        Assert.Equal(ProbeState.LoginRequired, ProbeReader.Read(fixture.Replace("subscriber_only", "needs_auth"), "", 0, true).State,
            "being given a file never overrides an explicit login demand");
        Assert.Equal(ProbeState.LoginRequired, ProbeReader.Read(fixture.Replace("\"height\":720", "\"has_drm\":true"), "", 0, true).State,
            "DRM blocked in account mode");
        var jar = Read("#HttpOnly_" + SiteRow + "www.youtube.com\tFALSE\t/live\tTRUE\t0\tN\tlocal\n" +
            ".youtube.com\tTRUE\t/\tTRUE\t1\tE\texpired\n");
        var original = new Uri("https://www.youtube.com/live/123");
        Assert.Equal("N=local; FakeKey=" + Dummy, jar.ForRequest(original, original), "domain and path precedence");
        Assert.Equal("FakeKey=" + Dummy, jar.ForRequest(original, new("https://www.youtube.com/livestream")), "path boundary");
        Assert.Equal("FakeKey=" + Dummy, jar.ForRequest(original, new("https://cdn.youtube.com/live")), "host-only rule");
        foreach (var addr in new[] { "https://youtube.com.bad/", "https://notyoutube.com/", "https://example.test/",
            "http://www.youtube.com/live", "https://youtube.com:8888/", "https://x@youtube.com/", "http://127.0.0.1/" })
            Assert.True(jar.ForRequest(original, new(addr)) == null && !SiteCookies.ValidEntry(AccountSite.YouTube, new(addr)),
                "must not send authorization to " + addr);
        string exported = Encoding.UTF8.GetString(jar.Export(false));
        Assert.True(!exported.Contains("expired") && !exported.Contains("\tFALSE\t0") && jar.LastExpiry == null,
            "expired values removed, session validity unknown, all real entries secure");
        Assert.Passed("single-site file validation, HttpOnly, HTTPS, path/host scope and cross-site redirect exclusions");
    }

    private static async Task LiveAsync(string root, string tools, string parser, AccountStore store)
    {
        var a = store.CreateSample(DateTimeOffset.UtcNow.AddMinutes(10), false);
        var b = store.CreateSample(DateTimeOffset.UtcNow.AddMinutes(10), true);
        var library = new TestSignalLibrary(Path.Combine(tools, "test-signal.zip"));
        await using var signal = new TestSignal(library, false, a);
        await using var other = new TestSignal(library, false, b);
        var plain = Link(signal.Link);
        var selected = plain.WithAccount(a);
        var alternate = Link(other.Link).WithAccount(b);
        var token = a.Read()!.SampleValue;
        Assert.True(a.Read()!.ForRequest(selected.Address, alternate.Address) == null, "no test jar across ports");
        var probe = new YtDlpProbe(parser);
        var log = new SessionLog();
        var channel = log.ForTask(1);
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var deny = await Task.WhenAll(probe.InspectAsync(plain, limit.Token, channel),
            probe.InspectAsync(plain.WithAccount(b), limit.Token, log.ForTask(2)));
        Assert.True(deny.All(x => x.State != ProbeState.Live) && signal.DeniedRequests >= 2, "public and wrong account denied");
        var matches = await Task.WhenAll(probe.InspectAsync(selected, limit.Token, channel),
            probe.InspectAsync(alternate, limit.Token, log.ForTask(2)));
        foreach (var info in matches)
        {
            Assert.Equal(ProbeState.Live, info.State, info.Message);
            Assert.True(info.Title == null && info.Channel == null && info.Thumbnail == null, "private metadata excluded");
        }
        EmptyTransfers(store);
        Assert.Passed("real yt-dlp against two isolated loopback accounts, public/wrong denied and parallel selections allowed");
        var service = new Recorder(probe, tools);
        var format = matches[0].Formats!.Single();
        var choices = await service.CheckAsync(selected, format, limit.Token, channel);
        Assert.True(choices.CanRewind, choices.Explanation);
        var job = new RecordingRequest(selected, "本机授权测试", format, root, RecordingContainer.Mkv,
            StartPoint.Beginning, TimeSpan.FromSeconds(3), choices.BeginningId) { Log = channel };
        var result = await service.RecordAsync(job, new Progress<RecordingProgress>(), limit.Token);
        Assert.True(result.Playable && Math.Abs(result.Duration.TotalSeconds - 3) < .25, result.Message);
        await using var verifier = new RecordingOrigin(root, tools);
        await verifier.DecodeAsync(result.FilePath!);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = probe.InspectAsync(selected, stop.Token, channel);
        while (!pending.IsCompleted && !Directory.EnumerateDirectories(store.TransferDirectory).Any())
            await Task.Delay(5, limit.Token);
        stop.Cancel();
        Assert.Equal(ProbeState.Cancelled, (await pending).State, "cancel parsing after creating jar");
        EmptyTransfers(store);
        store.Remove(a);
        Assert.Equal(ProbeState.LoginRequired, (await probe.InspectAsync(selected, default)).State, "no public fallback");
        string logText = string.Join('\n', log.Snapshot().Lines.Concat(log.Since(0).Select(x => x.Line)));
        foreach (string privateValue in new[] { token, b.Read()!.SampleValue, signal.Link, other.Link, root, "session.txt", "LD_Test" })
            Assert.True(!logText.Contains(privateValue), "private account data in diagnostics");
        Assert.Passed("account-bound preflight, media, MKV decode, cancellation cleanup, revocation and diagnostic privacy");
    }

    private static void EmptyTransfers(AccountStore store) =>
        Assert.True(!Directory.EnumerateFileSystemEntries(store.TransferDirectory).Any(), "residual transfer");
    internal static LinkInput Link(string url) =>
        LinkInput.TryCreate(url, out var result) ? result : throw new InvalidOperationException();
    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException) { return; }
        throw new InvalidOperationException("unexpected acceptance");
    }
}
