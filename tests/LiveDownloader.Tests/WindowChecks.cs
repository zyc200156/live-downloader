using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiveDownloader.App;
using LiveDownloader.App.ViewModels;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Tests;

internal static class WindowChecks
{
    public static async Task RunAsync(string root, string? snapshots)
    {
        var store = new PreferenceStore(Path.Combine(root, "window.json"));
        var probe = new FakeProbe((link, _) => Task.FromResult(link.Host == "waiting.example"
            ? new StreamInfo(ProbeState.Upcoming, "尚未开播，开播后可重新解析。")
            : new StreamInfo(ProbeState.Live, "", "春日音乐节 · 傍晚的露天舞台", "现场测试", Formats:
            [
                new("hd", null, 1920, 1080, 60, "高清", "H.264", "HLS", 1, 5000),
                new("sd", null, 1280, 720, 30, "标清", "H.264", "HLS", 0, 2800)
            ])));
        var window = CreateWindow(store, probe);
        await Settle();
        Capture(window, snapshots, "empty");
        var tasks = Find<TaskView>(window, "TaskPage");
        Click(Find<Button>(tasks, "AddButton"));
        var box = Find<TextBox>(window, "LinkBox");
        box.Text = "https://show.example/1\nhttps://show.example/1\nhttps://waiting.example/2\nbad";
        await Settle();
        Capture(window, snapshots, "add");
        Click(Find<Button>(window, "ConfirmButton"));
        await window.Board.WaitForIdleAsync();
        await Settle();
        Assert.Equal(4, window.Board.AllCount, "task count");
        Assert.Equal(1, window.Board.ReadyCount, "live count");
        Assert.Equal(3, window.Board.AttentionCount, "errors and duplicates");
        var all = Find<RadioButton>(tasks, "AllTab");
        var counter = (Border)all.Template.FindName("Counter", all);
        Assert.Equal("4", ((TextBlock)counter.Child).Text, "tab renders numeric count");
        Assert.True(box.Text.Length == 0, "submitted input was not cleared");
        Capture(window, snapshots, "tasks");
        window.Width = 1445;
        window.Height = 855;
        await Settle();
        Capture(window, snapshots, "scale175", 1.75);
        window.Width = 1160;
        window.Height = 750;

        Find<RadioButton>(window, "ShowSettings").IsChecked = true;
        var settings = Find<SettingsView>(window, "SettingsPage");
        var quality = Find<ComboBox>(settings, "QualityBox");
        quality.SelectedItem = window.Settings.Choices.Single(c => c.Height == 720);
        await Settle();
        Assert.True(window.Settings.HasChanges, "unsaved settings");
        Capture(window, snapshots, "settings");
        var selected = quality.SelectedItem;
        Assert.Equal(720, ((QualityChoice)selected).Height, "quality selector on settings page");
        Click(Find<Button>(settings, "SaveButton"));
        Assert.Equal(720, store.Load(out _).DefaultHeight, "saved height");
        Assert.Equal(1080, window.Board.Cards[0].Selected?.Height, "existing task unchanged");

        Find<RadioButton>(window, "ShowTasks").IsChecked = true;
        Click(Find<Button>(window, "TemporaryButton"));
        Find<TextBox>(window, "TemporaryPath").Text = root;
        Click(Find<Button>(window, "ConfirmButton"));
        Assert.Equal(root, window.Settings.EffectiveDirectory, "session folder");
        window.Board.Retry(window.Board.Cards[0]);
        await window.Board.WaitForIdleAsync();
        Assert.Equal(720, window.Board.Cards[0].Selected?.Height, "reparse honors saved height");
        await Settle();
        window.Width = 900;
        window.Height = 565;
        await Settle();
        Capture(window, snapshots, "compact");
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Settle();
        var recordButton = RecordingWindowChecks.ActionButton(tasks, window.Board.Cards[0], "RecordButton");
        var list = Find<ListBox>(tasks, "TaskList");
        Assert.True(recordButton.TransformToAncestor(list).Transform(new Point(recordButton.ActualWidth, 0)).X
            <= list.ActualWidth - SystemParameters.VerticalScrollBarWidth, "minimum width keeps card buttons reachable");
        Capture(window, snapshots, "minimum");
        window.Close();
        await Settle();
        Assert.True(!window.IsVisible, "window closes");
        var reopened = CreateWindow(store, probe);
        await Settle();
        Assert.True(!reopened.Settings.HasTemporary && reopened.Settings.DefaultHeight == 720, "restart preferences");
        Assert.Equal(0, reopened.Board.AllCount, "task URLs must not be restored");
        reopened.Close();
        await Settle();
        Assert.Passed("WPF add, statuses, preferences, directory switch, retry and close");
    }

    internal static MainWindow CreateWindow(PreferenceStore store, IStreamProbe probe, IRecorder? recorder = null,
        Core.Updates.ParserInstallation? updates = null)
    {
        var window = new MainWindow(store, probe, recorder, updates)
        {
            WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -25000, Top = -25000, Width = 1160, Height = 750,
            ResizeMode = ResizeMode.NoResize
        };
        window.Show();
        return window;
    }

    internal static T Find<T>(FrameworkElement parent, string name) where T : FrameworkElement =>
        (T)(parent.FindName(name) ?? throw new InvalidOperationException($"Missing element {name}"));

    internal static void Click(Button button)
    {
        Assert.True(button.IsEnabled && button.IsVisible, "button unavailable " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal static async Task Settle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    // Generated locally so neither the test nor its snapshots need a real person's photo.
    internal static byte[] Poster()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(62, 103, 148), Color.FromRgb(255, 194, 127), 90),
                null, new Rect(0, 0, 640, 360));
            dc.DrawEllipse(Brushes.PapayaWhip, null, new Point(448, 145), 60, 60);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(85, 103, 131)), null,
                Geometry.Parse("M0 260 L170 95 290 220 340 180 520 274 640 160 640 360 0 360Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(26, 65, 86)), null,
                Geometry.Parse("M0 216 L120 252 235 193 435 310 640 180 640 360 0 360Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(14, 40, 52)), null,
                Geometry.Parse("M0 245 L250 299 398 282 530 312 640 275 640 360 0 360Z"));
        }
        var pixels = new RenderTargetBitmap(640, 360, 96, 96, PixelFormats.Pbgra32);
        pixels.Render(visual);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static void Capture(MainWindow window, string? folder, string name, double scale = 1)
        => CaptureElement((FrameworkElement)window.Content, folder, name, scale);

    internal static void CaptureElement(FrameworkElement visual, string? folder, string name, double scale = 1,
        Brush? background = null)
    {
        if (folder == null) return;
        visual.UpdateLayout();
        int margin = background == null ? 0 : 16;
        var size = new Size(visual.ActualWidth + 2 * margin, visual.ActualHeight + 2 * margin);
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale),
            (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        // A nested card or dialog retains its layout offset. Render just that element so a
        // documentation snapshot never includes the surrounding window or a machine path.
        var offset = VisualTreeHelper.GetOffset(visual);
        if (offset == default && background == null) bmp.Render(visual);
        else
        {
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                var brush = new VisualBrush(visual)
                {
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(offset.X, offset.Y, visual.ActualWidth, visual.ActualHeight)
                };
                if (background != null) context.DrawRectangle(background, null, new Rect(size));
                context.DrawRectangle(brush, null, new Rect(new Point(margin, margin), visual.RenderSize));
            }
            bmp.Render(drawing);
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }
}
