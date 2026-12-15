# Windows 安装与 yt-dlp 更新

[首页](../README.md) · [使用与测试](windows.md) · [人工验收通过 #9](https://github.com/zyc200156/live-downloader/issues/9#issuecomment-7667288805)

## 选择下载包

[网页登录](authorization.md#网页登录)使用 [Windows 11 随系统提供的 WebView2 运行时](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)。若系统组件缺失或受限，仍可用公开模式及授权文本、文件。需要修复时请使用[微软官方下载页](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)的 Evergreen 运行时。应用不会自行安装浏览器。

| Windows 11 x64 | 使用方法 |
| --- | --- |
| 安装 EXE | 运行后选择本地空目录和桌面快捷方式。默认安装在 `%LOCALAPPDATA%\Programs\Live Downloader`，可从开始菜单启动。只为当前用户安装，安装过程可离线完成。 |
| 便携 ZIP | 完整解压到新目录，保留 `tools`，双击 `LiveDownloader.exe`。要更新解析器，请选择可写位置。 |

两种方式包含同一程序、运行时、录制工具、测试信号和[许可材料](../build/SOURCES.txt)，任选一种即可。验证版未签名。建议从仓库 Release 下载，运行前在下载目录用 PowerShell 核对输出与发布说明、同名 `.sha256` 文件是否一致。

```powershell
Get-FileHash .\LiveDownloader-0.10.1-Setup-x64.exe -Algorithm SHA256
```

## 升级和卸载

- 安装版请先停止任务并退出全部窗口，再运行更新的安装包。升级时沿用原目录。更换目录请先卸载。原有便携版可以另存，避免在旧目录中混合解压。
- 在 Windows「设置 → 应用 → 已安装的应用」选择 Live Downloader 并卸载。卸载移除安装文件、快捷方式和程序管理的更新副本，保留录制文件、历史和设置。请将日常录像保存到独立目录。
- 两种版本共享[当前用户的配置和历史](windows.md#本机数据)，分别管理自己的解析器。卸载也会保留本机记住的加密授权。不打算保留时请先在「账号管理」退出本机。

## 更新解析器

1. 在「偏好设置」点击「检查更新」。只在手动检查时联网查询 [yt-dlp 官方稳定版](https://github.com/yt-dlp/yt-dlp/releases/latest)，显示当前版本和可用版本。不会更新主程序、FFmpeg 或系统安装的工具。
2. 有新版本时，空闲可选「立即更新」。解析、复核或录制中可选「空闲时更新」。在任务页或设置页点「取消等待」，当前任务继续运行。所有窗口空闲后才开始切换。若点击确认时任务状态发生变化，按钮会改为当前可用的操作。请核对新提示，再次确认后才会安排更新。
3. 更新期间暂停新任务。可以点「后台运行」查看其他页面。等待或下载过程中退出程序会取消未完成的操作。完成后新任务直接使用新版。「运行日志」记录结果。
4. 如果提示访问失败或请求受限，稍后重试。校验或自检失败时保留原版本。若随包文件缺失或损坏，请重新安装或完整解压已校验的 ZIP。

## 实现和复测

- [安装脚本](../build/Installer.iss)使用 [Inno Setup](https://jrsoftware.org/inno-setup/) 的普通用户模式和 [AppMutex](https://jrsoftware.org/inno-setup/documentation/topic_setup_appmutex.htm)，配合应用持有的同名互斥体保护运行中的窗口。安装包由便携版同一目录生成。
- [下载模块](../src/LiveDownloader.Core/Updates/GitHubReleases.cs)检查 [GitHub 最新发布](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)的日期标签、渠道和文件大小，只允许预定的 HTTPS 主机。更新请求与站点登录信息隔离。
- [验签模块](../src/LiveDownloader.Core/Updates/ReleaseSignature.cs)使用 [Bouncy Castle](https://www.nuget.org/packages/BouncyCastle.Cryptography/2.7.0) 和[随程序固定的上游公钥](https://github.com/yt-dlp/yt-dlp/blob/2026.12.06/public.key)核验 [SHA2-256SUMS 及其签名](https://github.com/yt-dlp/yt-dlp#release-files)。公钥指纹为 `AC0C BBE6 848D 6A87 3464 AF4E 57CF 6593 3B5A 7581`，换钥需单独评审。仅接受 `yt-dlp.exe` 的唯一 SHA-256 记录。
- [组件管理](../src/LiveDownloader.Core/Updates/ParserInstallation.Update.cs)通过共享和独占文件句柄协调多个窗口。更新写入 `tools\updates` 的备用位置，校验哈希、运行 `--version` 自检后，才原子替换 `active.json`。每次使用前验证所选程序，异常时优先恢复上一个有效版本，再回退到[随包固定版本](../src/LiveDownloader.Core/yt-dlp.json)。
- [更新测试](../tests/LiveDownloader.Tests/UpdateChecks.cs)使用 [2026.12.12](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.12) 的真实签名、清单和程序，模拟网络响应。清单和签名按原字节以 Base64 保存在测试资源中，额外的程序仅供构建验证，不进发布包。[安装测试](../build/Test-Installer.ps1)使用独立的 Windows 临时环境，以相同 AppId 和较低安装版本号模拟升级，检查程序启动、快捷方式、卸载，以及保留的 MKV 能否解码。
