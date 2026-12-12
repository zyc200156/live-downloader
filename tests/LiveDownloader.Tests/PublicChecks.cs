using LiveDownloader.App.Controls;
using LiveDownloader.Core;

namespace LiveDownloader.Tests;

/// <summary>Opt-in smoke test. Use one authorized live URL per line. Never print the supplied URLs.</summary>
internal static class PublicChecks
{
    internal static async Task RunAsync(string root, string tool, string input, string? snapshots)
    {
        var window = WindowChecks.CreateWindow(new PreferenceStore(Path.Combine(root, "online.json")), new YtDlpProbe(tool));
        try
        {
            var error = window.Board.Add(await File.ReadAllTextAsync(input));
            Assert.True(error == null, error ?? "");
            await window.Board.WaitForIdleAsync().WaitAsync(TimeSpan.FromMinutes(9));
            await WindowChecks.Settle();
            var cards = window.Board.Cards;
            foreach (var card in cards)
                Console.WriteLine($"{card.NumberText}: {card.State}, {card.Formats.Count} formats, cover supplied: {card.Thumbnail != null}");
            Assert.True(window.Board.ReadyCount > 0, "no live input was recognized");
            var withCover = cards.FirstOrDefault(c => c.Thumbnail is not null);
            if (withCover != null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var image = await CoverLoader.LoadAsync(withCover.Thumbnail!, timeout.Token);
                Assert.True(image is { IsFrozen: true, PixelWidth: > 0, PixelHeight: > 0 }, "public thumbnail not decoded");
                Console.WriteLine($"PASS cover decoding {image!.PixelWidth}x{image.PixelHeight}");
            }
            await WindowChecks.Settle();
            WindowChecks.Capture(window, snapshots, "live");
            Assert.Passed("online desktop metadata check");
        }
        finally
        {
            window.Close();
            await WindowChecks.Settle();
        }
    }
}
