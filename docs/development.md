# 开发计划与验收

[项目首页](../README.md) · [产品需求](requirements.md) · [评审方案](https://github.com/zyc200156/live-downloader/issues/1#issuecomment-7651595205) · [评审结论](https://github.com/zyc200156/live-downloader/issues/1#issuecomment-7652586258)

[界面原型](../design/README.md)、[0.2.0 解析与设置](https://github.com/zyc200156/live-downloader/issues/2#issuecomment-7653753996)、[0.3.0 单路录制](https://github.com/zyc200156/live-downloader/issues/3#issuecomment-7655589731)、[0.4.0 多路与筛选](https://github.com/zyc200156/live-downloader/issues/6#issuecomment-7656826903)和 [0.5.0 日志与恢复](https://github.com/zyc200156/live-downloader/issues/7#issuecomment-7657839909)已通过人工验证。[中文右键菜单 #5](https://github.com/zyc200156/live-downloader/issues/5#issuecomment-7657838760)也已通过单独复测。

[0.6.0 账号管理 #8](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7665479424) 已通过本机人工验证，真实站点未测。[0.6.1 复测包](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7665895839)的检查项和进度条位置[已确认合适](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7666080632)。

[安装与更新 #9 已通过人工验收](https://github.com/zyc200156/live-downloader/issues/9#issuecomment-7667288805)，测试者确认全部项目通过，未另列环境或版本。[账号最新反馈](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7667289660)确认原复测项目通过，单站点 TXT 兼容性和网页登录体验继续在 #8 处理。

## 本轮修复

### 0.8.1 授权文件修复

- 文件选择和拖入走同一预览流程。首次打开时无需等待可视布局。更换、取消、切换方式或超时后清除预览和勾选。
- [虚构 TXT](examples/bilibili-demo.txt)供界面和自动测试共用。每条记录先核对站点和结构，再统计过期、重复与不兼容项。[错误编号](authorization.md#检查-txt-导入)只附行号和固定说明。仅经用户确认才保留兼容部分。
- 网页授权需要应用注册、对应接口权限和安全的回调服务。当前仍使用匿名编号，个人资料与直播权限分别评估。

### 0.8.2 抖音直播修复

[实站反馈](https://github.com/zyc200156/live-downloader/issues/10#issuecomment-7667614860)确认离线验证通过，实站开播时显示「无可用格式」。本轮支持另一组播放节点，同分辨率的不同档位可分别选择。节点、网页数据和画质限制按 [DY 编号](douyin.md)区分，仍需人工实站复测。

## 待人工验证

请使用对应 Issue 最新复测包。反馈注明实际版本，未测试的项目单独标出。

| 验收清单 | 主要检查 | 说明 |
| --- | --- | --- |
| [抖音直播 #10](https://github.com/zyc200156/live-downloader/issues/10#issuecomment-7668144815) | 原问题房间的公开与授权解析、画质、开录复核和短时试录。 | [直播间范围](douyin.md) |
| [账号授权 #8](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7667827152) | 首次拖入、文件预览、不兼容提示、取消和单站点 TXT 复测。 | [授权与退出](authorization.md) |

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
- **解析**　抖音直播间使用独立的网页状态解析，其他站点调用应用内的 yt-dlp。区分可录制格式、账号限制和直播状态。每个站点用授权样本验证，记录工具版本和能力。上游的 [`--live-from-start`](https://github.com/yt-dlp/yt-dlp#general-options) 仍属实验功能，不能单凭直播状态开放回看。
- **录制**　每路独立管理子进程、取消信号和输出文件。默认 MKV，兼容时采用 [FFmpeg 流复制](https://ffmpeg.org/ffmpeg.html#Streamcopy)。先写临时文件，停止时完成封装，用 [ffprobe](https://ffmpeg.org/ffprobe.html) 校验流与时长，成功后再改名。失败时保留片段，避免覆盖已有文件。
- **隐私**　从首次接入外部进程起，只保留允许展示的日志字段，原始输出先脱敏再缓存。凭据不得出现在进程命令行、日志或错误报告中。选择记住账号时用 [Windows DPAPI 的 CurrentUser 范围](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope) 加密。限制临时文件访问权限，退出或异常重启时清理。
- **组件**　首个验证包即固定随附工具的版本和校验值。更新时只处理应用自带的 yt-dlp，从[官方稳定版](https://github.com/yt-dlp/yt-dlp#update)获取文件，先用受信公钥核验[发布清单签名](https://github.com/yt-dlp/yt-dlp#release-files)，再比对 SHA-256。解析、录制均空闲后独占切换，运行版本自检，失败则恢复旧版。
- **交付**　采用 [.NET 自包含发布](https://learn.microsoft.com/en-us/dotnet/core/deploying/#publish-as-self-contained)。每次分发前核对实际构建的 [yt-dlp](https://github.com/yt-dlp/yt-dlp#licensing) 和 [FFmpeg](https://ffmpeg.org/legal.html) 许可，随包提供相应声明、所需源码或源码获取方式及校验值。

## Issue 流程

1. 开始前写清本步范围与验收项。新增需求在对应 Issue 说明安排阶段和理由。变更时同步更新文档，删除过时说明。
2. 需要人工验收时，在该 Issue 提供已构建、无需另装依赖的下载包、校验值、操作步骤、检查清单和反馈格式。标明模拟功能及尚未验证的环境。
3. 同一步骤的反馈和复测留在原 Issue。需要诊断材料时说明如何获取和脱敏。反馈应包括结论、版本与环境、检查项、实际表现和预期表现。
4. 收到人工「验证通过」评论后，同步确认结果，说明下一步开发内容，再关闭该 Issue。
