using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Accounts;
using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Douyin;
using LiveDownloader.Core.Updates;

namespace LiveDownloader.Core;

public sealed class YtDlpProbe(string executable, TimeSpan? timeout = null) : IStreamProbe
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly (string Version, string Hash) Identity = ReadIdentity();
    public static string Version => Identity.Version;
    internal static string BundledHash => Identity.Hash;
    public ParserInstallation Installation { get; } = new(executable);
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(45);
    internal DouyinProbe Rooms { get; init; } = DouyinProbe.Default;
    // Parsing, preflight and launch-time refreshes share the same process budget.
    private readonly SemaphoreSlim _slots = new(2, 2);

    private static (string, string) ReadIdentity()
    {
        using var stream = typeof(YtDlpProbe).Assembly.GetManifestResourceStream("yt-dlp.json")!;
        using var doc = JsonDocument.Parse(stream);
        return (doc.RootElement.Text("version")!, doc.RootElement.Text("sha256")!);
    }

    public Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken cancellation) =>
        InspectAsync(input, cancellation, default);

    public async Task<StreamInfo> InspectCardAsync(LinkInput input, CancellationToken cancellation, LogChannel log)
    {
        var info = await InspectAsync(input, cancellation, log).ConfigureAwait(false);
        var card = input.Account?.IsWeb == true ? info :
            await BilibiliRoomPage.CompleteAsync(input, info, cancellation).ConfigureAwait(false);
        if (input.Account != null && input.Account.Read() == null)
            return new(ProbeState.LoginRequired, input.AuthorizationError ?? "授权已变化或已过期，请重新选择账号。");
        return card;
    }

    public async Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken cancellation, LogChannel log)
    {
        if (input.AuthorizationError is { } problem) return new(ProbeState.LoginRequired, problem);
        try { await _slots.WaitAsync(cancellation).ConfigureAwait(false); }
        catch (OperationCanceledException) { return StreamInfo.Cancelled; }
        try { return await InspectOnceAsync(input, cancellation, log).ConfigureAwait(false); }
        finally { _slots.Release(); }
    }

    private async Task<StreamInfo> InspectOnceAsync(LinkInput input, CancellationToken cancellation, LogChannel log)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(_timeout);
        var token = limit.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            if (input.Account?.IsWeb == true)
                return await WebRoomProbe.InspectAsync(input, token, log).ConfigureAwait(false);
            if (DouyinDemo.Inspect(input) is { } sample) return sample;
            if (DouyinLink.IsPlatform(input.Address))
                return await Rooms.InspectAsync(input, token, log).ConfigureAwait(false);
            using var lease = Installation.EnterUse();
            using var selected = await Installation.SelectAsync(lease, token).ConfigureAwait(false);
            return await RunAsync((selected ?? lease).Name, input, token, log).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return cancellation.IsCancellationRequested ? StreamInfo.Cancelled : StreamInfo.Timeout;
        }
        catch (UpdateFailure) { return StreamInfo.ToolMissing; }
        catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33)
        {
            return new(ProbeState.ToolUnavailable, "yt-dlp 正在更新或被占用，请稍后重试。");
        }
        catch (Exception e) when (e is IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            if (token.IsCancellationRequested)
                return cancellation.IsCancellationRequested ? StreamInfo.Cancelled : StreamInfo.Timeout;
            return StreamInfo.ToolMissing;
        }
    }

    private static async Task<StreamInfo> RunAsync(string executable, LinkInput input, CancellationToken token, LogChannel log)
    {
        using var transfer = OpenTransfer(input);
        if (input.Account != null && transfer == null)
            return new(ProbeState.LoginRequired, "授权不可用，请检查账号状态和本地目录权限。");
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = transfer?.Folder ?? Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Utf8, StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8
        };
        string[] args =
        [
            "--ignore-config", "--no-plugin-dirs", "--no-js-runtimes", "--no-remote-components",
            "--no-cache-dir", "--no-playlist", "--playlist-end", "1", "--flat-playlist",
            "--simulate", "--skip-download", "--dump-single-json", "--no-progress",
            "--socket-timeout", "12", "--retries", "1", "--extractor-retries", "1",
            "--ignore-no-formats-error", "--encoding", "utf-8", "--batch-file", "-"
        ];
        foreach (var arg in args) start.ArgumentList.Add(arg);
        if (transfer != null)
        {
            start.ArgumentList.Add("--cookies");
            start.ArgumentList.Add(AccountTransfer.FileName);
        }
        if (input.Address.IsLoopback || transfer != null)
        {
            start.ArgumentList.Add("--proxy");
            start.ArgumentList.Add("");
        }
        using var process = new Process { StartInfo = start };
        token.ThrowIfCancellationRequested();
        log.Command(Tool.YtDlp, start.ArgumentList);
        if (!process.Start()) return StreamInfo.ToolMissing;
        using var registration = token.Register(() => Terminate(process));

        try
        {
            // The URL goes only to stdin. The tool sees a fixed relative name for its disposable jar.
            var output = DrainAsync(process.StandardOutput, 8 * 1024 * 1024, log);
            var errors = DiagnosticReader.ReadAsync(process.StandardError, log, Tool.YtDlp, 64 * 1024);
            await process.StandardInput.WriteLineAsync(input.Address.AbsoluteUri).ConfigureAwait(false);
            process.StandardInput.Close();
            await Task.WhenAll(output, errors, process.WaitForExitAsync(token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            log.Exit(Tool.YtDlp, process.ExitCode);
            var json = await output.ConfigureAwait(false);
            if (json.Overflow)
                return new(ProbeState.Failed, "站点返回的数据过大，请改用单个直播间链接。");
            if (input.Account != null && input.Account.Read() == null)
                return new(ProbeState.LoginRequired, "授权已变化或已过期，请重新选择账号。");
            return ProbeReader.Read(json.Text, await errors.ConfigureAwait(false), process.ExitCode, input);
        }
        finally
        {
            Terminate(process);
        }
    }

    private static AccountTransfer? OpenTransfer(LinkInput input)
    {
        if (input.Account == null || input.AuthorizationError != null) return null;
        try { return AccountTransfer.Begin(input.Account); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Security.SecurityException) { return null; }
    }

    private static async Task<(string Text, bool Overflow)> DrainAsync(StreamReader stream, int limit, LogChannel log)
    {
        var text = new StringBuilder();
        var buffer = new char[8192];
        bool overflow = false;
        int count;
        while ((count = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            int take = Math.Min(count, limit - text.Length);
            text.Append(buffer, 0, take);
            overflow |= take != count;
        }
        string json = text.ToString();
        log.Output(Tool.YtDlp, overflow ? "..." : json);
        return (json, overflow);
    }

    internal static void Terminate(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
        {
            // The launcher may exit between HasExited and Kill.
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception retry) when (retry is InvalidOperationException or Win32Exception) { }
        }
    }
}
