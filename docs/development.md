# 开发计划与验收

[项目首页](../README.md) · [产品需求](requirements.md) · [评审方案](https://github.com/zyc200156/live-downloader/issues/1#issuecomment-7651595205) · [评审结论](https://github.com/zyc200156/live-downloader/issues/1#issuecomment-7652586258)

[界面原型](../design/README.md)、[0.2.0 解析与设置](https://github.com/zyc200156/live-downloader/issues/2#issuecomment-7653753996)、[0.3.0 单路录制](https://github.com/zyc200156/live-downloader/issues/3#issuecomment-7655589731)、[0.4.0 多路与筛选](https://github.com/zyc200156/live-downloader/issues/6#issuecomment-7656826903)和 [0.5.0 日志与恢复](https://github.com/zyc200156/live-downloader/issues/7#issuecomment-7657839909)已通过人工验证。[中文右键菜单 #5](https://github.com/zyc200156/live-downloader/issues/5#issuecomment-7657838760)也已通过单独复测。

[0.6.0 账号管理 #8](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7665479424) 已通过本机人工验证，真实站点未测。[0.6.1 复测包](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7665895839)的检查项和进度条位置[已确认合适](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7666080632)。

[安装与更新 #9 已通过人工验收](https://github.com/zyc200156/live-downloader/issues/9#issuecomment-7667288805)，测试者确认全部项目通过，未另列环境或版本。[账号早期复测](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7667289660)确认原复测项目通过，并提出单站点 TXT 兼容性和网页登录需求。

[0.8.2 抖音直播 #10](https://github.com/zyc200156/live-downloader/issues/10#issuecomment-7668548109) 已通过人工验证。公开与授权解析均可用。播放节点、同分辨率的不同档位及错误编号见[抖音直播](douyin.md)。[账号导入 #8](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7668799025) 已能导入兼容记录并解析。当时匿名录制正常，授权录制遇到访问拒绝。

[0.9.0 便携版实测](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7670467988)已确认哔哩哔哩授权导入、房间资料、超清与原画能用。当时 HLS 短片首尾有停顿。[抖音房间资料 #11](https://github.com/zyc200156/live-downloader/issues/11#issuecomment-7670468561)和[清除历史 #12](https://github.com/zyc200156/live-downloader/issues/12#issuecomment-7670466964)已通过人工验证。详见[构建与复测记录](windows.md#验证记录)。

[0.9.1 便携版](https://github.com/zyc200156/live-downloader/releases/tag/v0.9.1-preview.1)的[哔哩哔哩原画 HLS #8](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7672147322)、[录像命名 #13](https://github.com/zyc200156/live-downloader/issues/13#issuecomment-7672020742)和[抖音刷新 #14](https://github.com/zyc200156/live-downloader/issues/14#issuecomment-7672021503)均已通过人工验证。HLS [实测组合](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7672019964)为 AVC、MKV、10 秒、PotPlayer。命名实测为哔哩哔哩单路，抖音反馈未列分项。见[验证记录](windows.md#验证记录)。

[网页登录与多站点识别 #15](https://github.com/zyc200156/live-downloader/issues/15) 的[首轮反馈](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7674518244)确认抖音已测项目通过，其他站点的授权文件未测。0.10.1 针对[扫码回跳与更多登录入口](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7674807178)复测。根据[第二轮反馈](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7739033907)，哔哩哔哩登录和原画显示正常，HLS 和 FLV 都收到 HTTP 403，可选项目未测。

0.10.2 让哔哩哔哩的网页解析和媒体请求使用一致的浏览器标识，补充[按直播链接选择网站](authorization.md#按链接选择网站)、虎牙与斗鱼试用入口、[默认录制时长和目录按钮](windows.md#默认录制时长和目录按钮)。Firefox 仅接受用户提供的单站点文件。真实账号复测通过前保留 #15。

## 后续维护

- 每次更新解析或录制组件时，复测分片首尾音画、匿名与标题切换、历史恢复和抖音同场刷新。安装包与便携包核对版本和校验值。
- 新问题按下方 [Issue 流程](#issue-流程)单独跟进。0.10.2 为未签名验证版。支持范围见[账号授权](authorization.md)。

## 开发阶段

| 阶段 | 交付内容 | 验收重点 |
| --- | --- | --- |
| 1 · 解析与设置 | 桌面程序、真实直播解析、任务卡片、默认画质和目录、临时目录 | 混合提交有效、重复、未开播和无效链接，逐项核对结果。打开实际目录，重启后仅保留默认设置。 |
| 2 · 单路录制 | 起点、限时、录到下播、停止确认、封装和历史 | 用授权测试流检查起点、时长、音画同步及可播放性。切换目录不影响在录任务。 |
| 3 · 多路与筛选 | 并发上限、批量匹配、全部取消 | 至少三路并行。验证超限、无匹配、取消确认、停止单路和停止全部的影响范围。 |
| 4 · 日志与恢复 | 命令行日志、两类导出、断线重试和片段恢复 | 检查筛选和脱敏。模拟断网、链接失效、磁盘满和异常退出，核对文件和错误状态。 |
| 5 · 账号 | 直接授权、文件导入、本机记住、过期与退出 | 用专用测试账号验证授权范围、凭据保护和临时文件清理。 |
| 6 · 安装与发布 | 离线安装器、组件更新、快捷方式、升级和卸载 | 在干净的 Windows 11 x64 系统验证自选路径、空闲更新、取消等待、校验失败回退及录制文件保留。 |

每个阶段都在 Windows 11 x64 检查常用缩放比例，并复测 2560 × 1600、175% 缩放。解析或录制期间应可操作界面。多路阶段记录测试机配置、各路码率、CPU、内存和写盘速度，复核停止后进程和文件句柄能否释放。

## 实现方式

- **桌面端**　C#、[.NET 10 LTS](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)、WPF 和 MVVM。界面只呈现任务状态。后台限并发执行解析和录制，异步读取进程输出，合并频繁的进度通知。
- **解析**　网页登录只从独立 WebView2 会话读取当前房间对应的播放器资料。其他方式下，抖音用专用解析，其他站点调用随包 yt-dlp。区分可录制格式、账号限制和直播状态。每个站点用授权样本验证，记录工具版本和能力。上游的 [`--live-from-start`](https://github.com/yt-dlp/yt-dlp#general-options) 仍属实验功能，不能单凭直播状态开放回看。
- **分片开头与结尾**　音画合在一起、带初始化段的 HLS 先在内存暂存开头，最多 8 MiB、4 段或累计 6 秒后不再等下一段。用 [ffprobe](https://ffmpeg.org/ffprobe.html) 检查首路视频的首个关键帧，按视频时间基换算解码时间与输入起点之差，避免微小的舍入误差跳过整组画面。原数据只下载一次，流复制时按[较短轨道收尾](https://ffmpeg.org/ffmpeg.html)。无法确定起点时仍做成片检查，画面晚于声音超过 0.35 秒则保留片段并提示。
- **抖音刷新**　[过一段时间再开录](douyin.md#过一段时间再开录)时，按当前房间和直播场次保留所选规格，重新取得播放地址。换场或原规格不可用时，等待确认新画质。真实站点只检查公开页面，录制测试使用自制信号。
- **录像命名**　[文件名预览](windows.md#录像文件名)与成片共用同一时间戳和编号。预览时间与历史开始时间分开，旧恢复记录沿用原时间。授权标题须主动开启，偏好只保存开关，不保存标题。
- **录制**　每路独立管理子进程、取消信号和输出文件。默认 MKV，兼容时采用 [FFmpeg 流复制](https://ffmpeg.org/ffmpeg.html#Streamcopy)。先写临时文件，停止时完成封装，用 [ffprobe](https://ffmpeg.org/ffprobe.html) 校验流与时长，成功后再改名。失败时保留片段，避免覆盖已有文件。
- **隐私**　从首次接入外部进程起，只保留允许展示的日志字段，原始输出先脱敏再缓存。凭据不得出现在进程命令行、日志或错误报告中。选择记住账号时用 [Windows DPAPI 的 CurrentUser 范围](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope) 加密。限制临时文件访问权限，退出或异常重启时清理。
- **组件**　首个验证包即固定随附工具的版本和校验值。更新时只处理应用自带的 yt-dlp，从[官方稳定版](https://github.com/yt-dlp/yt-dlp#update)获取文件，先用受信公钥核验[发布清单签名](https://github.com/yt-dlp/yt-dlp#release-files)，再比对 SHA-256。解析、录制均空闲后独占切换，运行版本自检，失败则恢复旧版。
- **交付**　采用 [.NET 自包含发布](https://learn.microsoft.com/en-us/dotnet/core/deploying/#publish-as-self-contained)。每次分发前核对实际构建的 [yt-dlp](https://github.com/yt-dlp/yt-dlp#licensing) 和 [FFmpeg](https://ffmpeg.org/legal.html) 许可，随包提供相应声明、所需源码或源码获取方式及校验值。

## Issue 流程

1. 开始前写清本步范围与验收项。新增需求在对应 Issue 说明安排阶段和理由。变更时同步更新文档，删除过时说明。
2. 需要人工验收时，在该 Issue 提供已构建、无需另装依赖的下载包、校验值、操作步骤、检查清单和反馈格式。标明模拟功能及尚未验证的环境。
3. 同一步骤的反馈和复测留在原 Issue。需要诊断材料时说明如何获取和脱敏。反馈应包括结论、版本与环境、检查项、实际表现和预期表现。
4. 收到人工「验证通过」评论后，同步确认结果，说明下一步开发内容，再关闭该 Issue。
