using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using LiveDownloader.App;
using LiveDownloader.Core;

namespace LiveDownloader.Tests;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                foreach (string theme in new[] { "Icons", "Style", "Inputs" })
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri($"pack://application:,,,/LiveDownloader;component/Theme/{theme}.xaml")
                    });

                using var temp = new TestFolder();
                var trace = new BindingErrors();
                PresentationTraceSources.DataBindingSource.Listeners.Add(trace);
                var snapshots = Option(args, "--snapshots");
                if (snapshots != null) Directory.CreateDirectory(snapshots);
                if (args.Contains("--duration-only"))
                {
                    await DurationChecks.RunAsync(temp.Root, snapshots);
                    await MultiWindowChecks.RunAsync(temp.Root, snapshots);
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                if (args.Contains("--web-only"))
                {
                    await WebSessionChecks.RunAsync(temp.Root, snapshots, Option(args, "--media-tools"));
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                if (args.Contains("--sites-only"))
                {
                    await WebsiteChecks.RunAsync(temp.Root, snapshots);
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                if (args.Contains("--bilibili-only"))
                {
                    await BilibiliLiveChecks.RunAsync(temp.Root, Option(args, "--media-tools"), snapshots);
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                if (args.Contains("--history-only"))
                {
                    await HistoryClearChecks.RunAsync(temp.Root, snapshots);
                    if (Option(args, "--media-tools") is { } historyTools && Option(args, "--tool") is { } historyParser)
                        await HistoryRecordingChecks.RunAsync(temp.Root, historyTools, historyParser);
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                if (args.Contains("--multi-signal-only"))
                {
                    await MultiSignalChecks.RunAsync(temp.Root,
                        Option(args, "--media-tools") ?? throw new ArgumentException("Missing --media-tools"),
                        Option(args, "--tool") ?? throw new ArgumentException("Missing --tool"), snapshots);
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                if (!args.Contains("--updates-only") && !args.Contains("--accounts-only"))
                    await DouyinChecks.RunAsync(temp.Root, Option(args, "--media-tools"), Option(args, "--tool"), snapshots);
                if (args.Contains("--douyin-only"))
                {
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                await UpdateChecks.RunAsync(temp.Root, Option(args, "--tool"), Option(args, "--new-parser"), snapshots);
                if (args.Contains("--updates-only"))
                {
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                await WebSessionChecks.RunAsync(temp.Root, snapshots, Option(args, "--media-tools"));
                await AccountChecks.RunAsync(temp.Root, Option(args, "--media-tools"), Option(args, "--tool"));
                await WebsiteChecks.RunAsync(temp.Root, snapshots);
                await BilibiliLiveChecks.RunAsync(temp.Root, Option(args, "--media-tools"), snapshots);
                await AccountWindowChecks.RunAsync(temp.Root, snapshots);
                if (Option(args, "--media-tools") is { } accountTools && Option(args, "--tool") is { } accountParser)
                    await AccountWindowChecks.RecordAsync(temp.Root, accountTools, accountParser, snapshots);
                if (args.Contains("--accounts-only"))
                {
                    if (args.Contains("--test-clipboard")) await MenuChecks.RunAsync(temp.Root, snapshots, true);
                    Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                    app.Shutdown(0);
                    return;
                }
                CoreChecks.Run(temp.Root);
                await LogChecks.RunAsync(temp.Root);
                await RetryChecks.ReadsAsync(temp.Root);
                await BoardChecks.RunAsync();
                await BatchChecks.RunAsync(temp.Root);
                await ToolChecks.RunAsync(temp.Root, Option(args, "--tool"));
                await RecordingChecks.RunAsync(temp.Root, Option(args, "--media-tools"), Option(args, "--tool"));
                await DurationChecks.RunAsync(temp.Root, snapshots);
                await WindowChecks.RunAsync(temp.Root, snapshots);
                await LogWindowChecks.RunAsync(temp.Root, snapshots);
                await MultiWindowChecks.RunAsync(temp.Root, snapshots);
                await HistoryClearChecks.RunAsync(temp.Root, snapshots);
                await MenuChecks.RunAsync(temp.Root, snapshots, args.Contains("--test-clipboard"));
                if (Option(args, "--media-tools") is { } tools)
                {
                    if (Option(args, "--tool") is { } parser)
                    {
                        await HistoryRecordingChecks.RunAsync(temp.Root, tools, parser);
                        await MultiSignalChecks.RunAsync(temp.Root, tools, parser, snapshots);
                        await OutageWindowChecks.RunAsync(temp.Root, tools, parser, snapshots);
                    }
                    await RecordingWindowChecks.RunAsync(temp.Root, tools, snapshots);
                }
                if (Option(args, "--live-file") is { } links)
                    await PublicChecks.RunAsync(temp.Root, Option(args, "--tool") ??
                        throw new ArgumentException("--live-file requires --tool"), links, snapshots);
                Assert.True(trace.Errors.Count == 0, string.Join(Environment.NewLine, trace.Errors.Take(5)));
                Console.WriteLine("All checks passed.");
                app.Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                app.Shutdown(1);
            }
        };
        return app.Run();
    }

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private sealed class BindingErrors : TraceListener
    {
        internal List<string> Errors { get; } = [];
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) Errors.Add(message);
        }
    }
}

internal static class Assert
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Equal<T>(T expected, T actual, string message)
        => True(EqualityComparer<T>.Default.Equals(expected, actual), $"{message}: expected {expected}, got {actual}");

    public static void Passed(string name) => Console.WriteLine("PASS " + name);
}

internal sealed class TestFolder : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("LiveDownloaderTests-").FullName;
    public void Dispose() => Directory.Delete(Root, recursive: true);
}

internal sealed class FakeProbe(Func<LinkInput, CancellationToken, Task<StreamInfo>> inspect) : IStreamProbe
{
    public Task<StreamInfo> InspectAsync(LinkInput input, CancellationToken token) => inspect(input, token);
}
