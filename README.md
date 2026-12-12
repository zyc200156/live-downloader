# Live Downloader · 直播下载器

Windows 11 x64 桌面程序，当前版本 **0.2.0** 支持批量解析公开直播、选择画质和管理保存位置。实际录制与文件封装将在后续阶段实现。

[下载 Windows x64 验证包（76 MiB）](https://github.com/zyc200156/live-downloader/releases/download/v0.2.0-preview.1/LiveDownloader-0.2.0-win-x64.zip) · [SHA-256](https://github.com/zyc200156/live-downloader/releases/download/v0.2.0-preview.1/LiveDownloader-0.2.0-win-x64.zip.sha256) · [0.2.0 人工验证通过](https://github.com/zyc200156/live-downloader/issues/2#issuecomment-7653753996)

[构建与测试](docs/windows.md) · [产品需求](docs/requirements.md) · [开发计划](docs/development.md)

## 快速使用

1. 完整解压 Windows x64 验证包，双击 `LiveDownloader.exe`。程序未签名，随包提供 .NET 运行时与 yt-dlp。请保留同级 `tools` 目录。
2. 点击「添加直播」或按 `Ctrl+N`，粘贴本人有权访问的公开直播链接，每行一条，按 `Ctrl+Enter` 确认。需要联网。
3. 在卡片里查看封面、直播状态和可用格式。可以取消、重试、修改链接或移除任务。「需处理」汇总未开播、无可用格式、重复和失败等结果。
4. 在「偏好设置」选择默认分辨率与目录，点击「保存设置」或按 `Ctrl+S`。临时目录仅在本次会话生效。退出时清空链接和任务。

支持范围随平台、地区和直播状态变化。当前不导入账号。请勿粘贴密码、Cookie 或带凭据的链接。

## 设计资料

[已通过评审的界面原型、22 张效果图及快捷方式图标](design/README.md)展示完整产品设计。原型中的录制、账号、更新和安装均为演示。
