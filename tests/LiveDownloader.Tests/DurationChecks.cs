using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static class DurationChecks
{
    public static async Task RunAsync(string root, string? snapshots)
    {
        var file = Path.Combine(root, "limit-setting.json");
        var store = new PreferenceStore(file);
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            DirectoryPath = root, DefaultHeight = 720, RecordingLimit = 2, UseAuthorizedRoomTitle = true
        }));
        var old = store.Load(out var warning);
        Assert.True(warning == null && old.DefaultDuration == null && old.RecordingLimit == 2 && old.UseAuthorizedRoomTitle,
            "older preferences keep unlimited recording and other values");
        foreach (var invalid in new[] { TimeSpan.Zero, TimeSpan.FromTicks(12345678), TimeSpan.FromHours(100),
                     TimeSpan.FromSeconds(-1) })
            Assert.True(!store.TrySave(old with { DefaultDuration = invalid }, out _) && store.Load(out _) == old,
                "reject fractional and invalid recording defaults before writing");
        var model = new SettingsViewModel(store);
        model.Duration.Timed = true;
        foreach (var (h, m, s) in new[] { ("", "0", "0"), ("100", "", ""), ("0", "60", "0"),
                     ("0", "0", "60"), ("a", "1", "0"), ("01", "-1", "1") })
        {
            (model.Duration.Hours, model.Duration.Minutes, model.Duration.Seconds) = (h, m, s);
            Assert.True(model.HasChanges && model.Save() == DurationDraft.Error && store.Load(out _) == old,
                "invalid draft cannot replace the saved preference");
        }
        model.Discard();
        Assert.True(model.Duration.UntilEnd && !model.HasChanges, "discard invalid duration");
        foreach (var value in new[] { TimeSpan.FromSeconds(1), new TimeSpan(24, 0, 5), RecordingRequest.MaxDuration })
        {
            model.Duration.Reset(value);
            Assert.True(model.Save() == null && !model.HasChanges && store.Load(out _) == old with { DefaultDuration = value },
                "whole seconds persist through 99:59:59");
        }
        Assert.Passed("default duration migration, boundaries, invalid input, discard and restart");

        var probe = new FakeProbe((_, _) => Task.FromResult(new StreamInfo(ProbeState.Upcoming, "")));
        var window = CreateWindow(store, probe);
        await Settle();
        var folder = Find<Button>(window, "OpenDirectory");
        var temporary = Find<Button>(window, "TemporaryButton");
        window.Width = 1680;
        // A short, fictitious path makes the size assertion independent of the test directory.
        var label = ((DockPanel)folder.Content).Children.OfType<TextBlock>().Single();
        label.SetCurrentValue(TextBlock.TextProperty, @"D:\test");
        await Settle();
        double x = folder.TransformToAncestor(window).Transform(new Point()).X;
        double next = temporary.TransformToAncestor(window).Transform(new Point()).X;
        Assert.True(folder.IsVisible && folder.ActualWidth is > 45 and < 160 && x > window.ActualWidth / 2 &&
            next - x - folder.ActualWidth is > 0 and < 20 && folder.InputHitTest(new Point(-50, 10)) == null,
            "the folder shortcut hugs the label, blank space is not clickable");
        var footer = (Grid)folder.Parent;
        CaptureElement(footer, snapshots, "folder-shortcut", background: new SolidColorBrush(Color.FromRgb(15, 18, 22)));
        label.SetCurrentValue(TextBlock.TextProperty, @"D:\" + new string('长', 120));
        window.Width = window.MinWidth;
        await Settle();
        var right = temporary.TransformToAncestor(window).Transform(new Point(temporary.ActualWidth, 0)).X;
        Assert.True(label.TextTrimming == TextTrimming.CharacterEllipsis && folder.ActualWidth <= 460 &&
            right <= window.ActualWidth && folder.ActualWidth > 30, "long path keeps the other controls visible");
        Assert.Passed("WPF compact folder target, blank-space hit testing and long path at minimum width");

        window.Width = 1120;
        Find<RadioButton>(window, "ShowSettings").IsChecked = true;
        var settings = Find<SettingsView>(window, "SettingsPage");
        var timed = Find<RadioButton>(settings, "DefaultTimed");
        var until = Find<RadioButton>(settings, "DefaultUntilEnd");
        var hours = Find<TextBox>(settings, "DefaultHours");
        var minutes = Find<TextBox>(settings, "DefaultMinutes");
        var seconds = Find<TextBox>(settings, "DefaultSeconds");
        var save = Find<Button>(settings, "SaveButton");
        await Settle();
        Assert.True(timed.IsChecked == true && hours.Text == "99" && minutes.Text == "59" && seconds.Text == "59" &&
            !save.IsEnabled, "long duration restored in the editor");
        hours.Text = "26"; minutes.Text = "5"; seconds.Text = "7";
        await Settle();
        Click(save);
        Assert.True(store.Load(out _).DefaultDuration == new TimeSpan(26, 5, 7), "save from time fields");
        until.IsChecked = true;
        await Settle();
        Assert.True(save.IsEnabled && !hours.IsVisible, "switch to unlimited");
        window.Settings.Discard();
        await Settle();
        Assert.True(timed.IsChecked == true && hours.IsVisible && !save.IsEnabled, "discard restores the timed choice");
        hours.Text = "1"; minutes.Text = "30"; seconds.Text = "0";
        await Settle();
        CaptureElement(Find<Grid>(settings, "DurationSetting"), snapshots, "default-duration",
            background: new SolidColorBrush(Color.FromRgb(22, 25, 30)));
        until.IsChecked = true;
        await Settle();
        Click(save);
        Assert.True(store.Load(out _) == old && window.Settings.DefaultDuration == null,
            "disable default duration without changing unrelated preferences");
        window.Close();
        await Settle();
        Assert.Passed("WPF default recording duration, save, disable and discard");
    }
}
