# Live Downloader · 直播下载器

Windows 11 x64 桌面程序。**0.3.1** 支持批量解析公开直播、选择画质、单路录制和查看录制历史。输入框右键菜单已改为中文。

[下载 Windows x64 验证包（约 104 MiB）](https://github.com/zyc200156/live-downloader/releases/download/v0.3.1-preview.1/LiveDownloader-0.3.1-win-x64.zip) · [SHA-256](https://github.com/zyc200156/live-downloader/releases/download/v0.3.1-preview.1/LiveDownloader-0.3.1-win-x64.zip.sha256) · [发布说明](https://github.com/zyc200156/live-downloader/releases/tag/v0.3.1-preview.1)

[0.3.0 人工验收通过](https://github.com/zyc200156/live-downloader/issues/3#issuecomment-7655589731) · [构建与测试](docs/windows.md) · [产品需求](docs/requirements.md) · [开发计划](docs/development.md)

## 快速使用

1. 将 Windows 验证包完整解压到新目录，保留 `tools` 目录，双击 `LiveDownloader.exe`。程序未签名，随包提供 .NET 运行时、yt-dlp、FFmpeg 和 ffprobe。
2. 在「偏好设置」选本地目录、分辨率和默认封装格式，按 `Ctrl+S` 保存。临时目录只影响本次会话中之后启动的录制。
3. 按 `Ctrl+N`，点击「添加测试直播」即可试录带时间码和提示音的本机信号。也可以每行粘贴一条已获授权的公开直播链接，按 `Ctrl+Enter` 确认。
4. 在直播卡片选择画质，点「录制」，复核起点、时长、格式和目录，再点「开始录制」。可以录到下播、指定时长或手动停止。
5. 从「录制历史」播放成片或打开所在目录。中断时保留已有的 `.part` 片段。关闭程序会清空任务和临时目录，保存的偏好和历史保留。

本版本一次录制一场，支持未加密的 HLS 与 HTTP-FLV。「从头开始」取决于是否能确认开播分片。平台、地区和登录限制会影响可用格式。请勿输入密码、Cookie 或私密链接。

## 设计资料

[已通过评审的界面原型、22 张效果图及快捷方式图标](design/README.md)展示完整产品设计。正式版目标和各阶段实现范围见[开发计划](docs/development.md)。
