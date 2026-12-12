# Windows 解析验证版

[首页](../README.md) · [Issue #2](https://github.com/zyc200156/live-downloader/issues/2) · [后续阶段](development.md)

## 0.2.0 的范围

[Windows 验证包与校验值](https://github.com/zyc200156/live-downloader/releases/tag/v0.2.0-preview.1)由[此次 Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/48986079490)生成。[发布分支](https://github.com/zyc200156/live-downloader/blob/3feac59e93c0950c5653f3c2717148028795e086/.github/workflows/preview-windows.yml)与[源代码提交](https://github.com/zyc200156/live-downloader/commit/9b5f8e04b61175db85c4b2cfefbad9aba27ba591)之间只增加了本次发布工作流。

- .NET 10 WPF 桌面端，每批至多 20 条，最多保留 200 张卡片。2 路并发解析，每条最多等待 45 秒。逐项取消、修改、移除和重试。相同链接忽略片段标识，保留路径大小写和查询参数。
- 使用随包的 [yt-dlp 2026.12.06](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.06) 获取元数据。用标准输入传递链接，禁用用户配置、插件目录和外部 JS 运行时。只读取公开内容，不提供登录、录制或组件更新。部分站点需要额外的 [JavaScript 运行时](https://github.com/yt-dlp/yt-dlp/wiki/EJS)，当前不保证支持。
- 只显示有可用媒体地址的候选项。排除已标记的 DRM、预览图和缺少配套音频的纯视频。相同显示规格保留优先项。默认分辨率匹配失败时回退到最高可用项。缺失参数不推测，封面失败时保留占位图。
- 设置保存在 `%LOCALAPPDATA%\LiveDownloader\preferences.json`。只保存默认目录与分辨率，先写临时文件再替换。关闭窗口会取消解析，链接、卡片和临时目录不写入设置。

## 开发与验证

使用 Windows x64、PowerShell 7.2 或更高版本及 [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)（见 [global.json](../global.json)）。在仓库根目录运行以下命令。

```powershell
./build/Publish.ps1
```

首次构建会联网还原运行时包，获取并校验工具与许可文件。脚本执行测试、[自包含单文件发布](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)并写出 `.artifacts/LiveDownloader-0.2.0-win-x64.zip` 与 `.sha256`。完整解压后可直接运行，验证人员无需安装 SDK。许可和源码入口见 [SOURCES.txt](../build/SOURCES.txt)。

```powershell
# 依赖准备好后，可单独运行桌面程序或离线测试
dotnet run --project src/LiveDownloader.App
dotnet run --project tests/LiveDownloader.Tests -- --tool .build-cache/yt-dlp.exe
```

| 检查 | 覆盖范围 |
| --- | --- |
| 核心逻辑 | 输入校验、直播状态、分离音轨、画质回退、错误脱敏、设置损坏和目录失效 |
| 任务队列 | 并发限制、混合成功与失败、重复、取消、重试、过期结果与退出清理 |
| 真实进程 | 本机回环 HLS 清单含 1080p 59.94 fps 和 720p 30 fps，检查不请求媒体分片、超时和中途取消 |
| 桌面窗口 | 通过 WPF 控件添加、筛选计数、选择画质、切换临时目录和关闭重开。传入 `--snapshots <目录>` 可输出本机布局图 |
| 联网抽测 | 可在测试命令末追加 `--live-file <本地文本文件>`，每行一个已获授权的公开地址，至少一条须正在直播。输入文件与截图应保留在仓库外 |

实测过 Mux 公开 HLS 直播与点播样本、哔哩哔哩公开直播间。可用画质、封面和开播状态以本次解析为准。未开播和登录限制另用固定元数据及错误样本覆盖。

[0.2.0 人工验证通过](https://github.com/zyc200156/live-downloader/issues/2#issuecomment-7653753996)，覆盖混合解析、画质、打开目录、临时目录和重启。

## 代码入口

- [Core](../src/LiveDownloader.Core) 管理输入、进程、格式和设置。版本与校验值集中在 [yt-dlp.json](../src/LiveDownloader.Core/yt-dlp.json)。
- [App](../src/LiveDownloader.App) 的 `ViewModels` 管理任务和偏好，`Views` 负责交互，`Controls` 与 `Theme` 负责封面和样式。
- [Tests](../tests/LiveDownloader.Tests) 使用独立临时设置，不修改用户的保存目录。
