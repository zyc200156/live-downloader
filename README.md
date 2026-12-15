# Live Downloader

Windows 11 x64 桌面程序，支持批量解析、选择画质和同时录制 1 至 6 路。**0.10.2 验证版** 可保存[默认录制时长](docs/windows.md#默认录制时长和目录按钮)，按[直播链接选择网站](docs/authorization.md#按链接选择网站)，并试用虎牙和斗鱼扫码登录。

| 任选一份 | 下载 | 校验 |
| --- | --- | --- |
| 离线安装，可选安装目录和桌面快捷方式 | [安装 EXE（118.3 MiB）](https://github.com/zyc200156/live-downloader/releases/download/v0.10.2-preview.1/LiveDownloader-0.10.2-Setup-x64.exe) | [SHA-256](https://github.com/zyc200156/live-downloader/releases/download/v0.10.2-preview.1/LiveDownloader-0.10.2-Setup-x64.exe.sha256) |
| 便携使用，完整解压后运行 | [便携 ZIP（117.5 MiB）](https://github.com/zyc200156/live-downloader/releases/download/v0.10.2-preview.1/LiveDownloader-0.10.2-win-x64.zip) | [SHA-256](https://github.com/zyc200156/live-downloader/releases/download/v0.10.2-preview.1/LiveDownloader-0.10.2-win-x64.zip.sha256) |

[发布说明](https://github.com/zyc200156/live-downloader/releases/tag/v0.10.2-preview.1) · [安装与组件更新](docs/installation.md) · [使用与构建](docs/windows.md) · [需求](docs/requirements.md) · [开发计划](docs/development.md)

[本轮复测 #15](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7742360764) 重点核对哔哩哔哩网页登录后的原画 HLS 与 FLV。新版让解析和录制使用同一浏览器标识，[上一版收到的 HTTP 403](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7739033907) 仍待真实账号复测。

**0.9.1 便携版实测**　[哔哩哔哩原画 HLS #8](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7672147322)、[授权录像命名 #13](https://github.com/zyc200156/live-downloader/issues/13#issuecomment-7672020742)和[抖音刷新 #14](https://github.com/zyc200156/live-downloader/issues/14#issuecomment-7672021503)均已通过人工验证。详见[验证记录](docs/windows.md#验证记录)。

## 快速使用

1. 运行安装包，或将 ZIP 完整解压到新目录、双击 `LiveDownloader.exe`。验证版未签名，已带 .NET 运行时、yt-dlp、FFmpeg 和 ffprobe，安装包与便携版均可离线启动。网页登录使用 [Windows 11 的 WebView2](docs/installation.md#选择下载包)。升级前请先退出旧版。
2. 在「偏好设置」选本地目录、默认分辨率、录制时长、封装格式和并发上限，按 `Ctrl+S` 保存。默认 4 路，可设 1 至 6 路。
3. 按 `Ctrl+N`，点击「添加 3 路测试直播」即可本机试录。也可以每行粘贴一条已获授权的公开直播链接，按 `Ctrl+Enter` 确认。
4. 每张卡片可单独选择画质。「批量筛选」按分辨率与帧率预览待录制任务，确认后只改动匹配项，其余任务保留原画质并显示原因。
5. 点单路「录制」或「全部开始」，核对文件名、起点、时长、封装和目录后确认。授权录像默认匿名，可勾选[用直播间标题命名](docs/windows.md#录像文件名)。超过并发上限的任务不会自动开录。临时目录只影响本次会话中之后开始的录制。
6. 单路点「停止」，或用「全部取消」核对任务清单。确认后保留已录内容，点「继续录制」可放弃停止。到「录制历史」播放成片或打开目录。
7. 断线自动重试默认开启。录制测试直播时可点「模拟断线」。短时断线后观察进度恢复，持续断线会在 3 次重试后保留已有片段。
8. 在「运行日志」按级别和关键词筛选，点「导出日志」只保存匹配项。「导出原始日志」可预览并保存本次会话截至预览时的全部脱敏记录。退出后日志清空。
9. 若有中断片段，到「录制历史」点「恢复片段」另存为新 MKV，原文件保留。恢复无法补回未录到的部分。退出后任务和临时目录设置清空，保存的偏好与历史保留。
10. 可以[单条或批量清除录制历史](docs/windows.md#清除录制历史)。录像和片段会保留，清除后不再显示这条历史的恢复入口。

## 抖音直播

- **离线试录**　按 `Ctrl+N`，链接留空，保持「仅公开内容」，点「抖音离线样例」。选择画质，录制 10 秒后在「录制历史」检查画面与声音。样例只使用模拟房间和自制音画。
- **实际直播**　从电脑浏览器复制 `https://live.douyin.com/数字房间号`。仅录制本人有权访问和录制的未加密 HLS 或 FLV。公开与授权模式均可显示[房间资料](docs/douyin.md#直播间资料)。相同规格会区分码率或档位。[间隔一段时间再开录](docs/douyin.md#过一段时间再开录)时，换场或原规格不可用须重选。如提示无可用格式，反馈卡片上的 DY 编号即可。详见[链接范围、授权和常见提示](docs/douyin.md)。

## 账号管理

- **本机试录**　点「账号管理 → 创建测试账号」，再按 `Ctrl+N`，选中刚创建的账号并点「添加测试直播」。测试直播不需要真实授权。
- **网页登录**　在「账号管理」或「添加直播」点「网页登录」。哔哩哔哩、快手、TwitCasting、虎牙和斗鱼完成站内登录后点「确认登录并使用」。抖音点「使用本次会话」。虎牙、斗鱼仅试用数字房间内网页当前播放的未加密 FLV。见[支持范围](docs/authorization.md#网页登录)。
- **YouTube 与 Firefox**　「YouTube 授权」和「Firefox 等来源的文件」可导入已有的单站点 TXT 或 JSON，不读取日常浏览器。可用[虚构 JSON 样例](docs/examples/youtube-demo.json)按[导入说明](docs/authorization.md#youtube-和-firefox-文件)预览后取消。
- **哔哩哔哩直播**　可在「导入账号」输入本人已有的 SESSDATA。输入内容遮蔽，仅限本次使用。添加或修改直播时点「导入并选用」，保留已填链接。详见[直播卡片、画质和访问提示](docs/authorization.md#哔哩哔哩直播卡片与录制)。
- **授权文本与文件**　按可注册域名识别单站点 TXT 和 JSON。站点、账号权限和直播格式仍需单独验证。在「账号管理」点「选择文件…」或直接拖入，核对平台和条数。可先用[虚构 TXT](docs/examples/bilibili-demo.txt)试用，遇到问题可[按编号排查](docs/authorization.md#检查-txt-导入)。也可主动粘贴文本，请留意剪贴板历史与同步。勾选记住后才会加密保存。
- **退出本机**　未确认的输入闲置 5 分钟后清空，临时站点账号闲置 30 分钟或关闭程序后退出。使用中的任务不会因闲置中断。可手动退出一个或全部本机账号，网站和浏览器的登录不受影响。详见[授权方式、文件准备及退出范围](docs/authorization.md)。

支持未加密的 HLS 和 HTTP-FLV。「从头开始」取决于能否确认开播分片。平台、地区和登录限制会影响可用格式。请勿在链接框或反馈里填写密码、Cookie 或授权文件内容。

## 设计资料

[已通过评审的界面原型、22 张效果图及快捷方式图标](design/README.md)展示完整产品设计。正式版目标和各阶段实现范围见[开发计划](docs/development.md)。
