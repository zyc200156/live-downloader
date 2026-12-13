using LiveDownloader.Core.Logging;
using LiveDownloader.Core.Updates;

namespace LiveDownloader.App.ViewModels;

public enum UpdatePhase { Idle, Checking, Available, Waiting, Installing, Current, Done, Failed }

public sealed class ParserUpdateViewModel(ParserInstallation parser, Func<bool> localBusy, LogChannel log) : NotifyBase
{
    private CancellationTokenSource? _work;
    private StableRelease? _release;
    private bool _busy;
    private bool _closing;

    public UpdatePhase Phase { get; private set; }
    public string Current => parser.Version;
    public string? Offered => _release?.Version;
    public string Status { get; private set; } = "尚未检查";
    public string Description { get; private set; } = "手动检查官方稳定版，更新前会核验签名和文件。";
    public int Percent { get; private set; }
    public bool Checking => Phase == UpdatePhase.Checking;
    public bool Waiting => Phase == UpdatePhase.Waiting;
    public bool Installing => Phase == UpdatePhase.Installing;
    public bool Failed => Phase == UpdatePhase.Failed;
    public bool CanDefer => Phase is UpdatePhase.Available or UpdatePhase.Failed;
    public bool ShowBanner => Installing || Waiting;
    public bool ShowProgress => Installing || Checking;
    public bool ShowVersion => _release != null && Phase is UpdatePhase.Available or UpdatePhase.Waiting or UpdatePhase.Installing;
    public bool AllowTasks => !Installing;
    public bool AllowAction => !Checking;
    public string Action => Phase switch
    {
        UpdatePhase.Checking => "检查中…",
        UpdatePhase.Available => "查看更新",
        UpdatePhase.Waiting => "取消等待",
        UpdatePhase.Installing => "查看进度",
        UpdatePhase.Failed => "重新检查",
        _ => "检查更新"
    };
    public string ConfirmText => Phase switch
    {
        UpdatePhase.Available => _busy ? "空闲时更新" : "立即更新",
        UpdatePhase.Waiting => "取消等待",
        UpdatePhase.Installing or UpdatePhase.Checking => "后台运行",
        UpdatePhase.Failed => "重新检查",
        _ => "完成"
    };
    public string Banner => Waiting ? "yt-dlp 将在解析和录制全部结束后更新" : $"yt-dlp 正在更新  ·  {Percent}%";
    public string ProgressLabel => Checking ? "正在连接 GitHub" : $"更新进度  ·  {Percent}%";
    public Task Completion { get; private set; } = Task.CompletedTask;
    public event Action? Changed;

    public void Initialize()
    {
        if (Phase != UpdatePhase.Idle || _work != null) return;
        Start(RefreshAsync);
    }

    private async Task RefreshAsync(CancellationToken token)
    {
        // Local verification only, including a fallback check after a previous update.
        try { await Task.Run(() => parser.RefreshAsync(token), token); }
        catch (UpdateFailure ex) when (ex.Error == UpdateError.Busy) { return; }
        token.ThrowIfCancellationRequested();
        if (parser.FellBack)
            SetPhase(UpdatePhase.Idle, "已回退", "本机更新副本校验失败，已恢复可用版本。可重新检查更新。");
        else if (Current != Core.YtDlpProbe.Version)
            SetPhase(UpdatePhase.Idle, "已验证本机更新", "手动检查官方稳定版。");
    }

    public void Check()
    {
        if (Phase is UpdatePhase.Installing or UpdatePhase.Checking or UpdatePhase.Waiting || _closing) return;
        _release = null;
        Percent = 0;
        SetPhase(UpdatePhase.Checking, "正在检查更新", "只检查本应用使用的 yt-dlp 稳定版，不会更改系统安装的工具。");
        Start(async token =>
        {
            try { await Task.Run(() => parser.RefreshAsync(token), token); }
            catch (UpdateFailure ex) when (ex.Error == UpdateError.Busy) { /* Other windows can keep working. */ }
            var release = await parser.LatestAsync(token);
            token.ThrowIfCancellationRequested();
            if (!release.IsNewerThan(Current))
            {
                SetPhase(UpdatePhase.Current, "已是最新版本", "当前版本无需更新。");
                return;
            }
            _release = release;
            _busy = IsBusy();
            Offer();
        });
    }

    private void Offer() => SetPhase(UpdatePhase.Available, $"可更新至 {Offered}",
        _busy ? "有解析、复核或录制正在进行。可安排在全部结束后更新，等待期间能随时取消。" :
            $"下载约 {_release!.Size / 1048576d:0.#} MiB。更新时暂停新解析和录制，验证失败将保留原版本。");

    public void RefreshBusy()
    {
        if (Phase != UpdatePhase.Available) return;
        bool busy = IsBusy();
        if (busy == _busy) return;
        _busy = busy;
        Offer();
    }

    private bool IsBusy() => localBusy() || parser.IsInUse();

    public void Apply()
    {
        if (_closing || Phase != UpdatePhase.Available || _release is not { } release) return;
        // Re-evaluate the decision at confirmation to prevent an unnoticed change of action.
        bool busy = IsBusy();
        if (busy != _busy) { _busy = busy; Offer(); return; }
        Start(token => InstallWhenReadyAsync(release, token));
    }

    private async Task InstallWhenReadyAsync(StableRelease release, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!IsBusy())
            {
                Percent = 0;
                SetPhase(UpdatePhase.Installing, "正在验证发布清单", "更新时暂停新任务。点击「后台运行」可继续使用其他页面。");
                var progress = new Progress<UpdateProgress>(p =>
                {
                    if (!Installing || token.IsCancellationRequested) return;
                    Percent = p.Percent;
                    Status = p.Step switch
                    {
                        UpdateStep.Verifying => "正在验证发布清单",
                        UpdateStep.Downloading => "正在下载 yt-dlp",
                        UpdateStep.CheckingFile => "正在核对 SHA-256",
                        UpdateStep.Testing => "正在检查新版能否启动",
                        _ => "正在切换版本"
                    };
                    Notify(string.Empty);
                });
                try
                {
                    string installed = await Task.Run(() => parser.InstallAsync(release, progress, token), token);
                    Percent = 100;
                    SetPhase(UpdatePhase.Done, "更新完成", $"yt-dlp {installed} 已通过校验。后续任务使用新版，无需重启。");
                    return;
                }
                catch (UpdateFailure ex) when (ex.Error == UpdateError.Busy) { /* Another window started a job. */ }
            }
            if (!Waiting) SetPhase(UpdatePhase.Waiting, "等待空闲", "所有窗口的解析、复核和录制结束后开始更新。");
            await Task.Delay(350, token);
        }
    }

    public void CancelWait()
    {
        if (!Waiting) return;
        _work?.Cancel();
        _release = null;
        SetPhase(UpdatePhase.Idle, "已取消等待", "未更改解析组件。需要时可以重新检查。");
    }

    private void Start(Func<CancellationToken, Task> operation)
    {
        _work?.Cancel();
        var next = new CancellationTokenSource();
        _work = next;
        Completion = Task.WhenAll(Completion, RunAsync(next, operation));
    }

    private async Task RunAsync(CancellationTokenSource owner, Func<CancellationToken, Task> operation)
    {
        try { await operation(owner.Token); }
        catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
        catch (UpdateFailure) when (owner.IsCancellationRequested) { }
        catch (UpdateFailure error)
        {
            string status = Installing ? "更新未完成" : Checking ? "检查失败" : "组件校验失败";
            SetPhase(UpdatePhase.Failed, status, error.Message + (Installing ? " 已保留原版本。" : ""));
        }
        finally
        {
            if (_work == owner) _work = null;
            owner.Dispose();
        }
    }

    private void SetPhase(UpdatePhase phase, string status, string description)
    {
        Phase = phase;
        Status = status;
        Description = description;
        log.ParserUpdate(status, Current, phase == UpdatePhase.Failed ? description : null);
        Notify(string.Empty);
        if (!_closing) Changed?.Invoke();
    }

    internal void Shutdown()
    {
        _closing = true;
        _work?.Cancel();
    }
}
