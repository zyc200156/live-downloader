using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Updates;

namespace LiveDownloader.Tests;

internal static class UpdateChecks
{
    internal sealed record Fixture(string Version, long Size, string Sha256, byte[] Sums, byte[] Signature)
    {
        public StableRelease Release => new(Version, Size);
    }

    internal sealed class Source(Fixture sample, string? executable) : IReleaseSource
    {
        public StableRelease Release { get; set; } = sample.Release;
        public int Requests { get; private set; }
        public int Downloads { get; private set; }
        public bool BadSignature { get; set; }
        public bool BadFile { get; set; }
        public bool Offline { get; set; }
        public TaskCompletionSource? Hold { get; set; }

        public Task<StableRelease> LatestAsync(CancellationToken cancellation)
        {
            Requests++;
            if (Offline) throw new HttpRequestException("must-not-leak.invalid/token");
            return Task.FromResult(Release);
        }

        public Task<byte[]> ManifestAsync(StableRelease release, bool signature, CancellationToken cancellation) =>
            Task.FromResult(signature ? BadSignature ? [0, 1] : sample.Signature : sample.Sums);

        public async Task DownloadAsync(StableRelease release, Stream output, IProgress<UpdateProgress>? progress,
            CancellationToken cancellation)
        {
            Downloads++;
            progress?.Report(new(UpdateStep.Downloading, 42));
            if (Hold != null) await Hold.Task.WaitAsync(cancellation);
            using var input = File.OpenRead(executable!);
            await input.CopyToAsync(output, cancellation);
            if (!BadFile) return;
            output.Seek(0, SeekOrigin.Begin);
            output.WriteByte(0);
        }
    }

    public static async Task RunAsync(string root, string? bundled, string? candidate, string? snapshots)
    {
        using var data = typeof(UpdateChecks).Assembly.GetManifestResourceStream("yt-dlp-release.json")!;
        var sample = JsonSerializer.Deserialize<Fixture>(data)!;
        Assert.Equal(sample.Sha256, ReleaseSignature.Verify(sample.Sums, sample.Signature), "authentic signed SHA-256");
        var sums = (byte[])sample.Sums.Clone();
        sums[1] ^= 1;
        Reject(() => ReleaseSignature.Verify(sums, sample.Signature), UpdateError.Signature);
        byte[] signature = (byte[])sample.Signature.Clone();
        signature[^1] ^= 1;
        Reject(() => ReleaseSignature.Verify(sample.Sums, signature), UpdateError.Signature);
        Reject(() => ReleaseSignature.Verify(sample.Sums, [.. sample.Signature, .. sample.Signature]), UpdateError.Signature);
        Reject(() => ReleaseSignature.WindowsHash([.. sample.Sums, .. sample.Sums]), UpdateError.Checksum);
        Reject(() => ReleaseSignature.WindowsHash("malformed  yt-dlp.exe\n"u8.ToArray()), UpdateError.Checksum);
        Reject(() => ReleaseSignature.WindowsHash(Encoding.ASCII.GetBytes(sample.Sha256 + "  yt-dlp_arm64.exe")), UpdateError.Checksum);
        Assert.Passed("official OpenPGP signature, tampering, duplicate signatures, exact Windows artifact selection");
        await CheckHttpAsync();
        if (bundled == null || candidate == null) return;

        string directory = Directory.CreateDirectory(Path.Combine(root, "组件 更新")).FullName;
        string tool = Path.Combine(directory, "yt-dlp.exe");
        File.Copy(bundled, tool);
        string updates = Path.Combine(directory, "updates");
        var source = new Source(sample, candidate);
        var parser = new ParserInstallation(tool, source);
        var release = await parser.LatestAsync(default);
        var other = new ParserInstallation(tool, source);
        Assert.True(release.IsNewerThan(parser.Version), "fixture must be a real newer release");
        using (parser.EnterUse())
        {
            Assert.True(other.IsInUse(), "separate instance should detect active use");
            await ExpectAsync(other.InstallAsync(release, null, default), UpdateError.Busy);
        }
        source.BadSignature = true;
        await ExpectAsync(parser.InstallAsync(release, null, default), UpdateError.Signature);
        Assert.Equal(0, source.Downloads, "do not download an executable without an authenticated manifest");
        source.BadSignature = false;
        source.BadFile = true;
        await ExpectAsync(parser.InstallAsync(release, null, default), UpdateError.Checksum);
        source.BadFile = false;
        await ExpectAsync(parser.InstallAsync(new("2099.01.01", release.Size), null, default), UpdateError.Version);
        Assert.True(!Directory.EnumerateFiles(updates).Any(), "validation failures leave no active or staging file");
        Assert.Equal(YtDlpProbe.Version, parser.Version, "previous bundle still available after rejection");
        Assert.Passed("reader lock across installations, invalid signature before download, failed digest and wrong version");

        source.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int before = source.Downloads;
        using (var cancel = new CancellationTokenSource())
        {
            var installing = parser.InstallAsync(release, null, cancel.Token);
            await RecordingWindowChecks.Until(() => source.Downloads > before, "download running");
            await ExpectAsync(other.InstallAsync(release, null, default), UpdateError.Busy);
            var denied = await new YtDlpProbe(tool).InspectAsync(AccountChecks.Link("https://example.test/a"), default);
            Assert.Equal(ProbeState.ToolUnavailable, denied.State, "other process cannot parse during switch");
            cancel.Cancel();
            try { await installing; throw new InvalidOperationException("ignored cancellation"); }
            catch (OperationCanceledException) { }
        }
        source.Hold = null;
        Assert.True(!Directory.EnumerateFiles(updates).Any() && !parser.IsInUse(), "cancel removed staging files and lease");
        string state = Path.Combine(updates, "active.json");
        Directory.CreateDirectory(state);
        await ExpectAsync(parser.InstallAsync(release, null, default), UpdateError.Storage);
        Directory.Delete(state);
        Assert.True(!Directory.EnumerateFiles(updates).Any(), "failed receipt commit retained old version");
        Assert.Passed("exclusive install, cancellation, competing parser and atomic receipt failure");

        await parser.InstallAsync(release, null, default);
        var reboot = new YtDlpProbe(tool);
        await reboot.Installation.RefreshAsync(default);
        Assert.Equal(release.Version, reboot.Installation.Version, "version after restart");
        await using var hls = new LocalHls();
        var input = AccountChecks.Link(hls.BaseUrl + "/master.m3u8");
        Assert.Equal(ProbeState.Live, (await reboot.InspectAsync(input, default)).State, "updated parser runs");
        int requests = source.Downloads;
        await other.InstallAsync(release, null, default);
        await other.InstallAsync(new("2020.01.01", release.Size), null, default);
        Assert.Equal(requests, source.Downloads, "same version and downgrade blocked");
        await ExpectAsync(parser.InstallAsync(new("2099.01.01", release.Size), null, default), UpdateError.Version);
        Assert.Equal(release.Version, parser.Version, "failed second update preserves previous verified executable");
        var slot = Directory.GetFiles(updates, "*.exe").Single();
        using (var stream = File.OpenWrite(slot)) stream.WriteByte(0);
        await reboot.Installation.RefreshAsync(default);
        Assert.True(reboot.Installation.FellBack && reboot.Installation.Version == YtDlpProbe.Version, "corrupt slot fallback");
        Assert.Equal(ProbeState.Live, (await reboot.InspectAsync(input, default)).State, "bundle runs after fallback");
        File.WriteAllText(state, "{bad");
        await reboot.Installation.RefreshAsync(default);
        Assert.True(reboot.Installation.FellBack, "corrupt pointer fallback");
        Assert.True(File.ReadAllBytes(tool).SequenceEqual(File.ReadAllBytes(bundled)), "bundle bytes untouched");
        Assert.Passed("real signed stable update, restart, HLS, stale offer refusal, fallback after tampering and broken metadata");
        await UpdateWindowChecks.RunAsync(root, tool, candidate, sample, snapshots);
    }

    private static void Reject(Action operation, UpdateError error)
    {
        try { operation(); }
        catch (UpdateFailure exception) when (exception.Error == error) { return; }
        throw new InvalidOperationException($"Expected {error}");
    }

    private static async Task ExpectAsync(Task action, UpdateError error)
    {
        try { await action; }
        catch (UpdateFailure exception) when (exception.Error == error) { return; }
        throw new InvalidOperationException($"Expected {error}");
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
            Task.FromResult(response(request));
    }

    private static async Task CheckHttpAsync()
    {
        const string valid = """
            {"tag_name":"2026.12.12","prerelease":false,"draft":false,"assets":[
              {"name":"yt-dlp.exe","size":123,"state":"uploaded","browser_download_url":"https://bad.invalid"},
              {"name":"SHA2-256SUMS","size":512,"state":"uploaded"},
              {"name":"SHA2-256SUMS.sig","size":566,"state":"uploaded"}]}
            """;
        foreach (string bad in new[] { "{}", "not-json", valid.Replace("false", "true"),
            valid.Replace("uploaded", "unavailable"), valid.Replace("2026.12.12", "../bad"),
            valid.Replace("2026.12.12", "2026.02.30"), valid.Replace("123", "999999999"),
            valid.Replace("yt-dlp.exe", "yt-dlp_x86.exe"), valid.Replace("SHA2-256SUMS.sig", "yt-dlp.exe") })
            Reject(() => GitHubReleases.ParseRelease(Encoding.UTF8.GetBytes(bad)), UpdateError.Metadata);
        var seen = new List<Uri>();
        using var http = new HttpClient(new Handler(request =>
        {
            seen.Add(request.RequestUri!);
            return seen.Count switch
            {
                1 => new(HttpStatusCode.OK) { Content = new StringContent(valid) },
                2 => new(HttpStatusCode.Redirect) { Headers = { Location = new("https://bad.invalid/tracker") } },
                3 => new(HttpStatusCode.TooManyRequests),
                _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[124]) }
            };
        }));
        var api = new GitHubReleases(http);
        var info = await api.LatestAsync(default);
        await ExpectAsync(api.ManifestAsync(info, false, default), UpdateError.Network);
        Assert.True(seen.Count == 2 && seen[1].AbsoluteUri ==
            "https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/SHA2-256SUMS", "fixed GitHub destination");
        await ExpectAsync(api.LatestAsync(default), UpdateError.RateLimit);
        await ExpectAsync(api.DownloadAsync(info, Stream.Null, null, default), UpdateError.Checksum);
        Assert.Passed("stable metadata, date and size limits, redirect exclusions and rate limits");
    }
}
