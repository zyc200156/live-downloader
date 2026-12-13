using System.Windows;

namespace LiveDownloader.App;

public partial class App : Application
{
    // Inno Setup checks for this handle before upgrades and uninstalls. Multiple windows may coexist.
    private readonly Mutex _running = new(false, "LiveDownloader.zyc200156.Running");

    protected override void OnExit(ExitEventArgs e)
    {
        _running.Dispose();
        base.OnExit(e);
    }
}
