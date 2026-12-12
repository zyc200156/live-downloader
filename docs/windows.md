# Windows 单路录制验证版

[首页](../README.md) · [中文菜单补丁 #5](https://github.com/zyc200156/live-downloader/issues/5) · [开发阶段](development.md)

## 0.3.1 输入框菜单

[验证包及校验值](https://github.com/zyc200156/live-downloader/releases/tag/v0.3.1-preview.1)由 [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/48998623288)生成。[发布分支](https://github.com/zyc200156/live-downloader/blob/791295770da8bc3b3f9aed1bd71db54ef441abfe/.github/workflows/preview-windows.yml)相对[补丁源码](https://github.com/zyc200156/live-downloader/commit/ab88683a1ac6c56f47cad355d08ff9a1c423d720)仅增加发布工作流。23 组检查通过，包含 Windows 剪贴板实测。

「添加直播」与「修改链接」、指定时长和临时目录使用同一套中文右键菜单。剪切、复制、粘贴沿用 WPF 编辑命令，快捷键为 `Ctrl+X`、`Ctrl+C`、`Ctrl+V`。只读目录只允许复制选中的文字。

## 0.3.0 的范围

[验证包与校验值](https://github.com/zyc200156/live-downloader/releases/tag/v0.3.0-preview.1)由 [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/48994284126)生成。[发布分支](https://github.com/zyc200156/live-downloader/blob/8878c691d811525b4aaca511c320cde52fce215a/.github/workflows/preview-windows.yml)相对[本步源码](https://github.com/zyc200156/live-downloader/commit/edca2ee69bc65dff36d07a5214046df692554b4d)仅增加发布工作流。

- [0.2.0 已验收的解析与偏好设置](https://github.com/zyc200156/live-downloader/issues/2#issuecomment-7653753996)继续可用。每批最多 20 条，最多 200 张卡片，同时解析 2 条，每条最多等待 45 秒。可单独取消、编辑、重试或移除。
- [yt-dlp 2026.12.06](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.06) 只解析公开链接。未标明直播状态、需要账号、必须使用额外 JS 运行时或受保护的内容不保证可用。缺少目标分辨率时先选最高可用档，确认录制后不自动换档。
- 一次录制一场，支持未加密的 HLS 和 HTTP-FLV。打开录制选项和确认启动时都会重新检查直播与所选格式。录制期间可以解析其他链接。更换默认或临时目录不影响正在写入的文件。
- [FFmpeg 9.1](https://ffmpeg.org/download.html) 复制所选音视频流。默认 MKV，识别为 H.264、H.265、AV1 或 MPEG-4 视频搭配 AAC、MP3 或 AC3 时可选分片 MP4。实际播放仍需本机播放器支持相应编码。

| 操作 | 行为 |
| --- | --- |
| 从当前开始 | HLS 从最近的完整分片开始，可能比直播画面略早。HTTP-FLV 从本次连接提供的数据开始。 |
| 从头开始 | 要求 [EVENT 清单](https://www.rfc-editor.org/rfc/rfc8216.html#section-4.3.3.5)从序号 0 开始，开头未标缺失且复核时仍一致。独立音轨也需满足条件。滑动窗口不推断为完整回看。 |
| 指定时长 | 1 秒至 99 小时 59 分 59 秒。按实际录入媒体计算，受帧边界影响，提前下播即结束。 |
| 录到下播 | HLS 读取到结束标记，HTTP-FLV 读取到连接正常结束。网络错误、分片缺失和流切换可能导致中断。 |
| 停止与退出 | 先确认，取消则继续。停止后等待封装与校验。ffprobe 核对音视频轨道、已知分辨率、起始时间差和时长。通过才改名。中断时保留已有 `.part.mkv` 或 `.part.mp4`，不覆盖旧文件。 |

### 本机试录

1. 在「添加直播」的空输入框下点击「添加测试直播」。测试流由 FFmpeg 的 `testsrc2` 和 `sine` 生成，画面左上角有时间码，每秒有提示音。只在本机回环地址提供这组固定分片。再次添加会重开测试，移除卡片或退出程序关闭服务。
2. 共 90 秒，初始预留 10 秒供回看。先选「从头开始」和 5 秒，检查文件是否从零秒画面开始。再录「从当前开始」，确认画面已有时间偏移。可选录到下播或中途点停止。
3. 从「录制历史」查看状态、文件位置和时长。已中断的文件可能无法播放。自动重试、片段恢复、多路录制、账号和安装器按[开发计划](development.md)分阶段实现。

样例编码为 MPEG-4 Part 2 和 AAC。若系统播放器无法解码，请用支持这两种编码的播放器复核。

### 本次验证记录

- [0.3.0 已通过人工验收](https://github.com/zyc200156/live-downloader/issues/3#issuecomment-7655589731)，覆盖从头、从当前、限时、下播、停止与退出、目录、历史和实际直播。[右键菜单中文化](https://github.com/zyc200156/live-downloader/issues/5)单独跟踪。
- GitHub 构建和干净源码配合发布包组件均通过 21 组测试。重新下载 ZIP 后核对 SHA-256，运行包内 EXE 验证文件夹选择、两种起点、指定时长、停止确认和录制历史。
- 自制 1080p 59.94 fps H.264 / AAC 信号覆盖 TS、分片 MP4 和 HTTP-FLV。检查首帧和完整解码，并验证滑动清单中的独立音轨与断流时的片段保留。
- Mux 与哔哩哔哩公开样本只做解析和开录前检查。本次均可从当前开始，音频编码信息不足时使用 MKV。不同站点、播放器与实际屏幕缩放需人工验证。

### 本机数据

- `%LOCALAPPDATA%\LiveDownloader\preferences.json` 保存默认目录、分辨率和封装。`history\` 逐项保存标题、规格、结果、时间和本地文件位置。损坏条目会跳过并提示。早期版本的设置可继续使用。
- 不保存输入链接、临时目录偏好、请求头或解析器原始输出。直播链接经标准输入传给 yt-dlp。选中媒体由应用读取，经管道送入 FFmpeg，不将媒体链接写进命令行。分享截图时遮盖本地路径与账号。

## 从源码构建

验证人员只需解压发布包。开发机使用 Windows x64、PowerShell 7.2+、[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)（见 [global.json](../global.json)）和 [MSYS2 UCRT64](https://www.msys2.org/)。在 MSYS2 中安装 `make mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-nasm`。在仓库根目录用 PowerShell 运行以下命令。

```powershell
./build/Publish.ps1
```

[发布脚本](../build/Publish.ps1)校验上游文件，按 [ffmpeg.sh](../build/ffmpeg.sh) 编译未修改的 FFmpeg 源码，内嵌本次二进制 SHA-256，生成测试流，运行测试并自包含发布。输出为 `.artifacts/LiveDownloader-<版本>-win-x64.zip` 和 `.sha256`。随包附 FFmpeg 源码、构建参数和[第三方声明](../build/SOURCES.txt)。

MSYS2 安装在其他位置时传入 `-MsysBash <bash.exe 路径>`。复用自己按同一脚本编译的可信源码目录时可传 `-MediaDirectory <ffmpeg-9.1 目录>`。依赖准备好后，可单独运行应用或测试。

```powershell
dotnet run --project src/LiveDownloader.App
dotnet run --project tests/LiveDownloader.Tests -c Release -- --tool .build-cache/yt-dlp.exe --media-tools .build-cache
```

| 检查 | 覆盖范围 |
| --- | --- |
| [核心与任务队列](../tests/LiveDownloader.Tests) | 输入校验、错误脱敏、设置损坏、目录失效、格式选择、并发解析、重复、取消、重试和过期结果 |
| [录制链路](../tests/LiveDownloader.Tests/RecordingChecks.cs) | 自制 HLS、HTTP-FLV、独立音轨、TS、分片 MP4、起点首帧比对、限时、下播、手动停止、断流、过期起点和完整解码 |
| [窗口操作](../tests/LiveDownloader.Tests/RecordingWindowChecks.cs) | 在独立临时目录验证录制、目录锁定、停止、关闭和重启。传入 `--snapshots <目录>` 可输出布局图。 |
| [输入框菜单](../tests/LiveDownloader.Tests/MenuChecks.cs) | 默认检查中文文案、快捷键提示、选区、命令目标和只读状态。仅在临时测试机上给发布脚本加 `-TestClipboard` 测试真实剪切、复制和粘贴，该选项会覆盖剪贴板。 |
| 联网抽测 | 追加 `--live-file <文本文件>`，每行一个已获授权的公开地址，至少一条正在直播。只检查解析，样本与截图保留在仓库外。 |

[核心实现](../src/LiveDownloader.Core/Recording)负责清单、管道、校验和历史。[桌面端](../src/LiveDownloader.App)的 `ViewModels` 管理任务、录制和设置，`Views` 负责交互。
