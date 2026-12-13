# Live Downloader · 直播下载器

Windows 11 x64 桌面程序，支持批量解析、选择画质和同时录制 1 至 6 路。**0.7.0** 提供中文离线安装包及便携版。在「偏好设置」可手动检查 yt-dlp 稳定版，录制时可安排空闲更新。

| 任选一份 | 下载 | 校验 |
| --- | --- | --- |
| 离线安装，可选安装目录和桌面快捷方式 | [安装 EXE（117.8 MiB）](https://github.com/zyc200156/live-downloader/releases/download/v0.7.0-preview.1/LiveDownloader-0.7.0-Setup-x64.exe) | [SHA-256](https://github.com/zyc200156/live-downloader/releases/download/v0.7.0-preview.1/LiveDownloader-0.7.0-Setup-x64.exe.sha256) |
| 便携使用，完整解压后运行 | [便携 ZIP（116.9 MiB）](https://github.com/zyc200156/live-downloader/releases/download/v0.7.0-preview.1/LiveDownloader-0.7.0-win-x64.zip) | [SHA-256](https://github.com/zyc200156/live-downloader/releases/download/v0.7.0-preview.1/LiveDownloader-0.7.0-win-x64.zip.sha256) |

[发布说明](https://github.com/zyc200156/live-downloader/releases/tag/v0.7.0-preview.1) · [安装和更新验收 #9](https://github.com/zyc200156/live-downloader/issues/9#issuecomment-7666510312) · [账号体验 #8](https://github.com/zyc200156/live-downloader/issues/8) · [安装与组件更新](docs/installation.md) · [使用与构建](docs/windows.md) · [需求](docs/requirements.md) · [开发计划](docs/development.md)

## 快速使用

1. 运行安装包，或将 ZIP 完整解压到新目录、双击 `LiveDownloader.exe`。验证版未签名，已带 .NET 运行时、yt-dlp、FFmpeg 和 ffprobe，无需另装依赖。升级前请先退出旧版。
2. 在「偏好设置」选本地目录、默认分辨率、封装格式和并发上限，按 `Ctrl+S` 保存。默认 4 路，可设 1 至 6 路。
3. 按 `Ctrl+N`，点击「添加 3 路测试直播」即可本机试录。也可以每行粘贴一条已获授权的公开直播链接，按 `Ctrl+Enter` 确认。
4. 每张卡片可单独选择画质。「批量筛选」按分辨率与帧率预览待录制任务，确认后只改动匹配项，其余任务保留原画质并显示原因。
5. 点单路「录制」或「全部开始」，核对清单、起点、时长、封装和目录后确认。超过并发上限的任务不会自动开录。临时目录只影响本次会话中之后开始的录制。
6. 单路点「停止」，或用「全部取消」核对任务清单。确认后保留已录内容，点「继续录制」可放弃停止。到「录制历史」播放成片或打开目录。
7. 断线自动重试默认开启。录制测试直播时可点「模拟断线」。短时断线后观察进度恢复，持续断线会在 3 次重试后保留已有片段。
8. 在「运行日志」按级别和关键词筛选，点「导出日志」只保存匹配项。「导出原始日志」可预览并保存本次会话截至预览时的全部脱敏记录。退出后日志清空。
9. 若有中断片段，到「录制历史」点「恢复片段」另存为新 MKV，原文件保留。恢复无法补回未录到的部分。退出后任务和临时目录设置清空，保存的偏好与历史保留。

## 账号管理

- **本机试录**　点「账号管理 → 创建测试账号」，再按 `Ctrl+N`，选中刚创建的账号并点「添加测试直播」。测试直播不需要真实授权。
- **使用站点账号**　拖入本人有权使用的单站点 TXT 或 JSON 文件，或点「粘贴授权」输入同格式文本。自动识别哔哩哔哩或 YouTube，确认后才导入。请留意剪贴板历史与同步。新任务默认「仅公开内容」。请只处理获准访问和录制的直播。文件通过检查后，实际权限仍以站点响应为准。
- **本机保存**　默认仅本次有效，选择记住后由当前 Windows 用户加密保存。解析器在受限目录使用临时明文副本，结束后清理。详见[使用说明与测试边界](docs/windows.md)。

支持未加密的 HLS 和 HTTP-FLV。「从头开始」取决于能否确认开播分片。平台、地区和登录限制会影响可用格式。请勿在链接框或反馈里填写密码、Cookie 或授权文件内容。

## 设计资料

[已通过评审的界面原型、22 张效果图及快捷方式图标](design/README.md)展示完整产品设计。正式版目标和各阶段实现范围见[开发计划](docs/development.md)。
