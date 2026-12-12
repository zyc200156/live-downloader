# Live Downloader · 直播下载器

面向 Windows 11 x64 的多路直播录制工具，计划用 yt-dlp 解析直播，用 FFmpeg 录制和封装。

**当前进度**　[界面、图标与开发方案已通过人工评审](https://github.com/zyc200156/live-downloader/issues/1#issuecomment-7652586258)。现有程序是离线交互原型，直播、账号、组件更新与安装均为模拟操作，不能下载视频。

[下载 Windows 验证包 03](https://raw.githubusercontent.com/zyc200156/live-downloader/8c87507651aa8e080f6664012dd7fe0bef707229/artifacts/LiveDownloader-Preview-win-x64.zip) · [SHA-256](https://raw.githubusercontent.com/zyc200156/live-downloader/8c87507651aa8e080f6664012dd7fe0bef707229/artifacts/LiveDownloader-Preview-win-x64.zip.sha256) · [全部效果图与图标](design/README.md) · [产品需求](docs/requirements.md) · [开发计划与验收](docs/development.md)

完整解压后双击 `LiveDownloader.Preview.exe`。程序未签名，使用系统 WebView2。也可以用 Chrome 或 Edge 打开包内的 `Preview.html`。Windows 版可以打开本机目录，两版都能导出示例日志。请勿输入真实凭据。

![录制任务界面，含封面、录制进度、画质和保存位置](design/screens/01-tasks.webp)

下一步开发直播解析与偏好设置。站点和可选画质以实际解析结果为准。请仅处理自己有权录制的内容。
