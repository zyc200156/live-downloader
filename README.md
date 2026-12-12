# Live Downloader · 直播下载器

Windows 11 x64 桌面程序。**0.4.0** 支持批量解析公开直播、按分辨率和帧率预览画质、同时录制 1 至 6 路并查看历史。

[下载 Windows x64 验证包（约 114.4 MiB）](https://github.com/zyc200156/live-downloader/releases/download/v0.4.0-preview.1/LiveDownloader-0.4.0-win-x64.zip) · [SHA-256](https://github.com/zyc200156/live-downloader/releases/download/v0.4.0-preview.1/LiveDownloader-0.4.0-win-x64.zip.sha256) · [发布说明](https://github.com/zyc200156/live-downloader/releases/tag/v0.4.0-preview.1)

[0.4.0 人工验收通过](https://github.com/zyc200156/live-downloader/issues/6#issuecomment-7656826903) · [中文菜单复测 #5](https://github.com/zyc200156/live-downloader/issues/5) · [使用与构建](docs/windows.md) · [产品需求](docs/requirements.md) · [开发计划](docs/development.md)

## 快速使用

1. 将 ZIP 完整解压到新目录，保留 `tools`，双击 `LiveDownloader.exe`。验证版未签名，已带 .NET 运行时、yt-dlp、FFmpeg 和 ffprobe。
2. 在「偏好设置」选本地目录、默认分辨率、封装格式和并发上限，按 `Ctrl+S` 保存。默认 4 路，可设 1 至 6 路。
3. 按 `Ctrl+N`，点击「添加 3 路测试直播」即可本机试录。也可以每行粘贴一条已获授权的公开直播链接，按 `Ctrl+Enter` 确认。
4. 每张卡片可单独选择画质。「批量筛选」按分辨率与帧率预览待录制任务，确认后只改动匹配项，其余任务保留原画质并显示原因。
5. 点单路「录制」或「全部开始」，核对清单、起点、时长、封装和目录后确认。超过并发上限的任务不会自动开录。临时目录只影响本次会话中之后开始的录制。
6. 单路点「停止」，或用「全部取消」核对任务清单。确认后保留已录内容，点「继续录制」可放弃停止。到「录制历史」播放成片或打开目录。中断时保留已有的 `.part` 片段。退出后任务与临时目录设置会清空，已保存的偏好与历史保留。

支持未加密的 HLS 和 HTTP-FLV。「从头开始」取决于能否确认开播分片。平台、地区和登录限制会影响可用格式。请勿输入密码、Cookie 或私密链接。

## 设计资料

[已通过评审的界面原型、22 张效果图及快捷方式图标](design/README.md)展示完整产品设计。正式版目标和各阶段实现范围见[开发计划](docs/development.md)。
