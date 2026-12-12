using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core;

public sealed class YtDlpProbe(string executable, TimeSpan? timeout = null) : IStreamProbe
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly (string Version, string Hash) Identity = ReadIdentity();
    public static string Version => Identity.Version;
    private readonly string _executable = Path.GetFullPath(executable);
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(45);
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

    public async Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken cancellation, LogChannel log)
    {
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
            // Keep a read-only handle open while the pinned executable is in use.
            await using var tool = new FileStream(_executable, FileMode.Open, FileAccess.Read,
                FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            byte[] digest = await SHA256.HashDataAsync(tool, token).ConfigureAwait(false);
            if (!Convert.ToHexString(digest).Equals(Identity.Hash, StringComparison.OrdinalIgnoreCase))
                return StreamInfo.ToolMissing;
            return await RunAsync(input, token, log).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return cancellation.IsCancellationRequested ? StreamInfo.Cancelled : StreamInfo.Timeout;
        }
        catch (Exception e) when (e is IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            if (token.IsCancellationRequested)
                return cancellation.IsCancellationRequested ? StreamInfo.Cancelled : StreamInfo.Timeout;
            return StreamInfo.ToolMissing;
        }
    }

    private async Task<StreamInfo> RunAsync(LinkInput input, CancellationToken token, LogChannel log)
    {
        var start = new ProcessStartInfo(_executable)
        {
            WorkingDirectory = Path.GetDirectoryName(_executable)!,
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
        if (input.Address.IsLoopback)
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
            // Never include user input in command-line arguments, shell commands or temporary files.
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
            return ProbeReader.Read(json.Text, await errors.ConfigureAwait(false), process.ExitCode);
        }
        finally
        {
            Terminate(process);
        }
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

    private static void Terminate(Process process)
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
