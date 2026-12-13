using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using LiveDownloader.App.Views;
using LiveDownloader.Core;
using static LiveDownloader.Tests.WindowChecks;

namespace LiveDownloader.Tests;

internal static class MenuChecks
{
    public static async Task RunAsync(string root, string? snapshots, bool testClipboard)
    {
        var store = new PreferenceStore(Path.Combine(root, "menu.json"));
        var window = CreateWindow(store, new FakeProbe((_, _) => Task.FromResult(StreamInfo.Failed)));
        await Settle();
        var tasks = Find<TaskView>(window, "TaskPage");
        Click(Find<Button>(tasks, "AddButton"));
        var link = Find<TextBox>(window, "LinkBox");
        link.Text = "https://example.test/live";
        link.SelectAll();
        var menu = await OpenAsync(link);
        Assert.True(Item(menu, 0).IsEnabled && Item(menu, 1).IsEnabled, "selection enables cut and copy");
        CaptureElement(menu, snapshots, "edit-menu");
        CaptureElement(menu, snapshots, "edit-menu-175", 1.75);
        menu.IsOpen = false;
        link.Select(link.Text.Length, 0);
        menu = await OpenAsync(link);
        Assert.True(!Item(menu, 0).IsEnabled && !Item(menu, 1).IsEnabled, "no selection disables cut and copy");
        menu.IsOpen = false;
        if (testClipboard) await RoundTripAsync(link);
        string previous = link.Text;
        Click(Find<Button>(window, "QuickImport"));
        await Settle();
        var secret = Find<PasswordBox>(window, "SessionValue");
        var fileMode = Find<RadioButton>(window, "FileMode");
        Assert.True(fileMode.IsChecked == true && !secret.IsVisible, "non-Bilibili links open single-site import");
        Find<RadioButton>(window, "DirectMode").IsChecked = true;
        await Settle();
        Assert.True(secret.IsVisible && secret.ContextMenu is { Items.Count: 3 } &&
            Item(secret.ContextMenu, 2).Header as string == "粘贴", "masked Chinese menu");
        if (testClipboard)
        {
            try
            {
                Clipboard.SetText(AccountChecks.Dummy);
                secret.Paste();
                Assert.True(secret.Password == AccountChecks.Dummy, "explicit masked paste");
                Clipboard.SetText(AccountChecks.Dummy + "\r\nextra");
                secret.SelectAll();
                secret.Paste();
                await Settle();
                Assert.Equal(0, secret.Password.Length, "do not truncate multiline authorization");
                Assert.True(Find<TextBlock>(window, "Validation").IsVisible, "multiline refusal visible");
                Clipboard.SetText(new string('x', 4106));
                secret.Paste();
                Assert.Equal(0, secret.Password.Length, "do not truncate a long authorization");
                Clipboard.SetText(AccountChecks.Dummy);
                secret.Paste();
                Assert.True(secret.Password == AccountChecks.Dummy && !Find<TextBlock>(window, "Validation").IsVisible,
                    "valid paste after refusal");
                fileMode.IsChecked = true;
                Clipboard.SetText(AccountChecks.JsonFile);
                Click(Find<Button>(window, "PasteAccountButton"));
                Assert.True(Find<TextBlock>(window, "AccountFileHint").Text.Contains("哔哩哔哩"),
                    "structured Windows clipboard import");
            }
            finally { Clipboard.Clear(); }
        }
        Click(Find<Button>(window, "CancelButton"));
        await Settle();
        Assert.True(link.IsVisible && link.Text == previous && !window.Accounts.Items.Any(),
            "cancel must not paste authorization into the link editor");
        if (testClipboard) Assert.Passed("Windows clipboard authorization preview, cancellation and link isolation");
        Assert.Passed("default single-site import from another host and explicit masked direct editor");
        Click(Find<Button>(window, "CancelButton"));

        Click(Find<Button>(window, "TemporaryButton"));
        var path = Find<TextBox>(window, "TemporaryPath");
        path.SelectAll();
        var readOnly = await OpenAsync(path);
        Assert.True(path.IsReadOnly && !Item(readOnly, 0).IsEnabled && Item(readOnly, 1).IsEnabled &&
            !Item(readOnly, 2).IsEnabled, "read-only menu allows only copy");
        Assert.True(!ReferenceEquals(menu, readOnly), "popup is local to its own editor");
        readOnly.IsOpen = false;
        Click(Find<Button>(window, "CancelButton"));

        var panel = Find<RecordingPanel>(window, "RecordPanel");
        foreach (string name in new[] { "Hours", "Minutes", "Seconds" })
        {
            var number = Find<TextBox>(panel, name);
            Assert.True(number.ContextMenu is { Items.Count: 3 } &&
                Item(number.ContextMenu, 2).Header as string == "粘贴", name + " has a Chinese editor menu");
        }
        window.Close();
        await Settle();
        Assert.Passed("Chinese text menus, shortcut labels, routing, selection and read-only state");
    }

    private static MenuItem Item(ContextMenu menu, int index) => (MenuItem)menu.Items[index];

    private static async Task<ContextMenu> OpenAsync(TextBox box)
    {
        // Let a previous popup finish closing and release mouse capture before reusing it.
        await Settle();
        var menu = box.ContextMenu ?? throw new InvalidOperationException("missing edit menu");
        menu.PlacementTarget = box;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
        CommandManager.InvalidateRequerySuggested();
        await Settle();
        Assert.True(menu.IsOpen && menu.Items.Count == 3, $"edit menu opens on {box.Name}");
        string[] titles = ["剪切", "复制", "粘贴"];
        string[] keys = ["Ctrl+X", "Ctrl+C", "Ctrl+V"];
        RoutedCommand[] commands = [ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste];
        for (int i = 0; i < titles.Length; i++)
        {
            var item = Item(menu, i);
            Assert.Equal(titles[i], item.Header as string, "Chinese label");
            Assert.Equal(keys[i], item.InputGestureText, "shortcut hint");
            Assert.True(item.Command == commands[i] && item.CommandTarget == box, "native command targets current editor");
            Assert.True(item.ActualWidth > 140 && item.ActualHeight > 20, "menu row is visible");
        }
        return menu;
    }

    // Opt-in only on a disposable test desktop. Ordinary runs leave the clipboard alone.
    private static async Task RoundTripAsync(TextBox box)
    {
        string original = box.Text;
        async Task InvokeAsync(int index)
        {
            var popup = await OpenAsync(box);
            var item = Item(popup, index);
            Assert.True(item.IsEnabled, "enabled menu item " + index);
            var peer = new MenuItemAutomationPeer(item);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Settle();
            popup.IsOpen = false;
        }

        Clipboard.Clear();
        var menu = await OpenAsync(box);
        Assert.True(!Item(menu, 2).IsEnabled, "empty clipboard disables paste");
        menu.IsOpen = false;
        box.SelectAll();
        await InvokeAsync(1);
        Assert.Equal(original, Clipboard.GetText(), "menu copy");
        Assert.Equal(original, box.Text, "copy preserves input");
        box.SelectAll();
        await InvokeAsync(0);
        Assert.Equal("", box.Text, "menu cut");
        Assert.Equal(original, Clipboard.GetText(), "cut preserves clipboard text");
        await InvokeAsync(2);
        Assert.Equal(original, box.Text, "menu paste");
        Clipboard.Clear();
        Assert.Passed("Windows clipboard copy, cut and paste through the Chinese popup");
    }
}
