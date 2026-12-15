# Windows 使用与验证

[首页](../README.md) · [安装与组件更新 #9](installation.md) · [账号管理与网页登录](authorization.md) · [开发阶段](development.md)

## 默认录制时长和目录按钮

1. 打开「偏好设置」，在「默认录制时长」选择「录到下播」或「指定时长」。首次使用和从旧版升级默认录到下播。
2. 指定时长时填入时、分、秒，按 `Ctrl+S` 保存。空白按零计算，总时长最短 1 秒，最长 99 小时 59 分 59 秒。分和秒各不超过 59。
3. 单路「录制」和「全部开始」都带入保存值。在录制选项中改时长只影响本次。已开录的任务继续按原设置执行。若直播提前结束，按实际录到的内容保存。

![默认录制时长的两种选择](images/default-duration.png)

点击主窗口底部的文件夹图标或路径可打开当前目录。长路径会缩短显示，按钮以外的空白处不响应点击。

![底部的目录按钮和状态栏](images/folder-shortcut.png)

## 录像文件名

点任务卡「录制」或「全部开始」，先看预览，切换 MKV 或 MP4 时扩展名同步变化。公开任务沿用标题。授权任务默认用「授权直播」和编号。

- **只改本次**　在录制选项中勾选「授权录像用直播间标题命名」。多路时逐行核对，缺少可用标题的任务仍用编号。
- **以后都用**　在「偏好设置 → 录制与存储」打开同名开关并保存。下一次录制仍可临时取消勾选。
- **保存范围**　开启后，标题会出现在本地文件名、历史及中断恢复记录。分享文件或同步目录前请留意。退出账号或清除历史不会改名或删除录像。

![勾选后，预览显示自制直播标题和实际文件名](images/recording-name.png)

文件名由预览时间、处理后的标题、独立编号和扩展名组成。移除 Windows 不允许的字符，标题最多保留 48 个 UTF-16 单元。历史按实际开始时间排序。未完成的片段仍用独立编号，恢复时另存为 MKV，已有文件不变。

## 清除录制历史

在左侧进入「录制历史」。清除只移除本机的记录，**保留录像和中断片段**，不会停止正在录制的任务。它无法释放录像占用的空间。

- **单条**　点这条记录最右边的垃圾桶。即使勾选了其他行，这次也只处理这一条。
- **多条**　勾选左侧方框，再点「清除所选」。数字是当前选择的条数。「全选」包括滚动后才能看到的记录。再次点击可取消全选。
- **确认范围**　核对标题、时间和数量。点「取消」或按 Esc 会保留记录和选择。点「确认清除」后不能撤销。确认框打开后才完成的录制不在这次清单中。

![勾选两条自制样例，第三条未选择](images/history-select.png)

**需要恢复片段时请先取消清除。** 清除中断记录会一起移除「恢复片段」入口。恢复期间不能清除，清除期间不能恢复。遇到其他窗口占用、记录变化或权限问题，未清除的记录会留在列表中，可根据提示检查后重试。另一窗口的旧列表在重启后刷新。

![包含中断片段时的清除确认框](images/history-confirm.png)

首次试用时，建议只清除自制的测试记录，保留重要历史。可在清除前打开样例目录，重启后检查列表和原文件是否符合预期。

## 直播间资料与画质

| 平台 | 查看与复测 |
| --- | --- |
| [哔哩哔哩](authorization.md#哔哩哔哩直播卡片与录制) | 选择本人已有授权，核对房间资料和可选档位。原画、超清按实际提供情况列出。拒绝访问时记录模式、阶段与状态码。 |
| [抖音](douyin.md) | 按 `Ctrl+N` 可添加离线样例。实站优先使用电脑网页的完整数字房间地址。同规格用码率或档位区分。参考 [DY 编号及重新解析](douyin.md#过一段时间再开录)。 |

## 账号授权与退出

在「账号管理」选择文件或直接拖入。可先用[虚构 TXT](examples/bilibili-demo.txt)检查。预览应识别哔哩哔哩，可导入、过期或空值、重复各 1 条，第 8 行不兼容。可直接取消，也可勾选同意跳过后确认。详见[错误编号与复测步骤](authorization.md#检查-txt-导入)。

哔哩哔哩直播可填写本人的 SESSDATA。其他方式可用「授权文本或文件」。未确认的输入闲置 5 分钟清空，临时站点账号闲置 30 分钟自动退出。正在解析、复核或录制时不因闲置退出。详见[选择方式、准备文件和退出范围](authorization.md)。

### 先用本机信号试录

1. 在「账号管理」点「创建测试账号」，选 30 分钟，先不勾选记住。按 `Ctrl+N`，在「解析账号」里选该编号，点「添加测试直播」，选择从头开始并指定 10 秒。到「录制历史」播放成片。
2. 再创建一个已过期账号，检查它不出现在新任务选项里。重新导入，勾选「在本机记住这个账号」并重启。只有记住的账号会恢复。
3. 点「退出」，先取消，再确认。旧任务需重新选择账号。原文件和录制结果保留。测试账号只适用于用该账号新建的本机信号，换号后需要重新添加测试直播。

测试信号只在本机提供，使用随机生成的数据，缺失或不匹配的测试授权会被拒绝。全程无需真实站点文件。模拟结果不能证明真实站点可用。

### 使用自己的站点授权

| 操作 | 行为 |
| --- | --- |
| [网页登录](authorization.md#网页登录) | 在「账号管理」或「添加直播」可[按已填链接选择网站](authorization.md#按链接选择网站)，或选择全部网站。哔哩哔哩、抖音、快手、TwitCasting 在站内登录，虎牙和斗鱼可试用扫码。等站内跳转结束后再确认。 |
| 哔哩哔哩 | 在专用遮蔽框输入已有的 SESSDATA，只允许本次会话使用。不读取日常浏览器或代为注销站点。 |
| 授权文本或文件 | 在「账号管理」选文件或拖入，也可点「导入账号 → 授权文本或文件」主动粘贴。核对识别的平台和条数，按需确认。 |
| 添加时导入 | 点「解析账号」旁的「导入账号」，确认「导入并选用」后保留已填链接，当前任务选中新账号。点「返回」或按 Esc 放弃导入，保留原选择。 |
| 选择 | 新任务默认「仅公开内容」。需登录时选择账号，使用 `live.bilibili.com` 或 `www.youtube.com` 等本平台 HTTPS 完整链接。短链请先在浏览器确认最终直播间地址。混合提交时，平台不符的任务单独提示，不发起解析。 |
| 访问 | 解析和开录前复核使用同一个选择。录制时按请求重新检查授权，[域名和路径](https://www.rfc-editor.org/rfc/rfc6265#section-5.4)不匹配的媒体请求不附加登录信息。[哔哩哔哩](authorization.md#哔哩哔哩直播卡片与录制)、[抖音](douyin.md#直播间资料)和[其他可识别的公开直播](authorization.md#授权文本和文件)的授权任务可在本机显示房间资料，可在开录前选择[录像文件名](#录像文件名)，默认匿名。 |
| 状态 | 「网站已确认登录」表示上次检查时处于登录状态，可录画质由直播间决定。「需重新登录」时请重新登录并为任务选择账号。抖音和授权文件会显示「待站点验证」。到期时间取最后一条有效记录的期限，无期限的临时授权显示闲置退出时间。站点可提前注销登录，能否访问取决于实际权限。 |
| 换号或退出 | 先停止本窗口内相关解析和录制。重新导入保留本地编号，默认取消记住，确认后才替换。关联任务不会自动换号或改用公开模式。其他窗口下次取用已存账号时会检查版本，已发出的请求无法撤回。 |

只接受[单站点的授权数据](authorization.md#文件要求)。不同站点的数据混在一起、完全过期、无法确认站点或格式错误时会拒绝。

解析和限时录制的进度条在卡片内单独占一行，距上方内容 12 个设备无关单位，沿用卡片 16 个单位的内边距。用本机信号从当前开始录制 30 秒，检查小窗口和 175% 缩放下的目录、按钮与进度条。

请只处理获准访问和录制的直播。遇到站点明确拒绝、会员条件不满足或加密媒体时，请停止操作。反馈只提供平台、版本、脱敏后的状态和复现步骤，不要发送账号、Cookie、授权文件或私人链接。

## 安装与组件更新

运行离线安装 EXE 或完整解压 ZIP。手动检查 yt-dlp 稳定版请打开「偏好设置」。有解析或录制时可以安排空闲更新或取消等待。详见[安装、升级、回退和卸载](installation.md)。

## 日志与恢复

| 操作 | 范围和结果 |
| --- | --- |
| 查看运行日志 | 每个窗口独立记录本次会话。按时间显示系统或任务编号、命令、进度、警告和错误。按级别和关键词组合筛选。向上滚动会暂停跟随，点「跟随最新」恢复。 |
| 导出日志 | 仅保存当前筛选结果。无匹配时不可导出。 |
| 导出原始日志 | 预览打开瞬间的整个会话，每页 256 行。按应用接收顺序保留命令、标准输出、错误输出和退出码。确认后导出预览的全部页，不受筛选影响。取消不写文件。 |
| 断线自动重试 | 默认开启，在偏好设置保存后对新录制生效。网络读取中断、超时及暂时性 HTTP 错误按 1、2、4 秒间隔最多重试 3 次。等待期间仍占名额，可单独停止。失效链接、分片缺失、目录或磁盘错误不盲目重试。 |
| 续录 | HLS 仅重取失败的清单或分片。分片已传入部分数据时，重新读取并比对已送入 FFmpeg 的前缀摘要。HTTP-FLV 收到数据后，要求强 ETag 和精确字节范围。无法确认连续性时保留已写入的片段。 |
| 恢复片段 | 在「录制历史」选择中断任务的「恢复片段」。核对原始文件与另存位置后开始，支持取消。将可读音视频复制到新 MKV，检查轨道、起始时间差和时长后新增历史。原文件保留。 |

**日志范围**　两类日志均为带 BOM 的 UTF-8 文本。仅缓存经过筛选的字段，隐藏完整链接、请求头、账号、标题与个人路径。yt-dlp 和 ffprobe 的 JSON 只保留直播状态、规格、数量等诊断字段。未识别的工具文本显示为已隐藏。分享前请复核导出内容。

**恢复限制**　只接受本程序生成且仍在原位置的 `.part.mkv` 和 `.part.mp4`。不补录缺失时段。空文件、缺少可读音视频轨道或没有完整分片的文件可能无法恢复。磁盘空间不足时可另选本地目录。退出程序会取消正在进行的恢复并保留原片段。

### 在本机复测

1. 在「偏好设置」打开断线自动重试并保存。按 `Ctrl+N` 添加测试直播，选择「从头开始」「录到下播」和 MKV，确认开始。
2. 等有录制进度后，点该卡片「模拟断线 → 短时断线 → 开始测试」。前两次读取返回 HTTP 503，第 2 次重试后继续。再选择「持续断线」，连续四次读取失败后保留片段。仅本机信号提供此按钮。
3. 在「运行日志」用任务编号和 `WARN` 筛选并导出，再预览原始日志，对比两种文件。关闭程序后重新启动，到历史页尝试恢复。下播后可移除再添加测试直播。

## 多路录制与批量筛选

| 操作 | 范围和结果 |
| --- | --- |
| 调整并发上限 | 默认 4 路，1 至 6 路可选，保存后生效。旧版设置自动使用 4 路。降低上限不打断运行中的任务。左下角显示占用数和上限。 |
| 批量筛选 | 预览打开窗口时的全部待录制任务，包括其他标签页上的任务。分辨率按高度、帧率按界面显示的数值（最多两位小数）精确匹配，59.94 与 60 不等。不限时优先高分辨率、高帧率。指定的参数未知时不匹配。 |
| 应用筛选 | 只应用匹配项。未匹配的卡片保留原画质并显示原因，仍会参与「全部开始」，可先手动选档。取消预览不产生改动。已开录、解析中及预览后新到的任务不受影响。 |
| 全部开始 | 按列表顺序复核名额内的任务，逐路显示结果。只给可开录的任务提供共同支持的起点与封装，每路单独核对开播分片。确认后开始，跳过复核失败的条目，其他任务不会自动补位。 |
| 单路与全部停止 | 「停止」只处理选中任务。「全部取消」显示可停止的录制、进度和目录。确认停止清单内的任务，保留已录内容。「继续录制」放弃操作。自然结束的任务会从清单移除。 |
| 收尾与历史 | 每路有自己的 FFmpeg 进程、输出文件和取消信号。复核、录制和收尾占用名额，完成文件校验及历史写入后释放。某路故障不取消其他路。历史按开始时间倒序。 |

### 本机试录

1. 按 `Ctrl+N`，输入框留空，点「添加 3 路测试直播」。前两路提供 360p 30 fps 和 180p 25 fps，第三路只提供 180p 25 fps。点「添加测试直播」可单独加一路 180p。
2. 将前两路先选为 180p，批量筛选 360p、30 fps。取消后检查原选项，再确认应用，观察两路匹配和一路保留。点「全部开始」，确认清单、起点、时长、格式及目录。
3. 等进度前进后试「全部取消 → 继续录制」。再单独停止一路，确认「全部取消」只列出剩余两路。到「录制历史」核对三个文件。
4. 样例由 FFmpeg 的 `testsrc2` 和 `sine` 生成，含时间码与每秒提示音。每路 90 秒，初始预留 10 秒回看。下播后可移除再添加。最多保留 6 路本机信号，移除任务或退出会关闭相应回环服务。播放器需要支持 MPEG-4 Part 2 和 AAC。

## 直播源与录制行为

- [0.2.0 已验收的解析与偏好设置](https://github.com/zyc200156/live-downloader/issues/2#issuecomment-7653753996)继续可用。每批最多 20 条，最多 200 张卡片，解析与复核共用 2 个解析名额，每次执行最多等待 45 秒。可单独取消、编辑、重试或移除。
- [yt-dlp 2026.12.06](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.06) 默认仅解析公开链接。选择站点账号后，仍可能因平台权限、地区、JS 运行时或直播状态不明而无法录制。缺少目标分辨率时先选最高可用档，确认录制后不自动换档。
- 支持未加密的 HLS 和 HTTP-FLV。打开录制选项和确认启动时都会重新检查直播与所选格式。录制期间可以解析其他链接。更换默认或临时目录不影响正在写入的文件。
- [FFmpeg 9.1](https://ffmpeg.org/download.html) 复制所选音视频流。默认 MKV，识别为 H.264、H.265、AV1 或 MPEG-4 视频搭配 AAC、MP3 或 AC3 时可选分片 MP4。实际播放仍需本机播放器支持相应编码。

| 操作 | 行为 |
| --- | --- |
| 从当前开始 | HLS 读取最近的完整分片，可能比直播画面略早。音画合一的分片 MP4 会检查首个关键帧，必要时等下一段再开始计时。HTTP-FLV 从本次连接提供的数据开始。 |
| 从头开始 | 要求 [EVENT 清单](https://www.rfc-editor.org/rfc/rfc8216.html#section-4.3.3.5)从序号 0 开始，开头未标缺失且复核时仍一致。独立音轨也需满足条件。滑动窗口不推断为完整回看。 |
| 指定时长 | 1 秒至 99 小时 59 分 59 秒。按实际录入媒体计算，受帧边界影响。音画合一的分片 MP4 按较短轨道收尾，提前下播时文件可能短于设定时长。 |
| 录到下播 | HLS 读取到结束标记，HTTP-FLV 读取到连接正常结束。网络错误、分片缺失和流切换可能导致中断。 |
| 停止与退出 | 先确认，取消则继续。停止后等待封装与校验。ffprobe 核对音视频轨道、已知分辨率、起始时间差和时长。通过才改名。中断时保留已有 `.part.mkv` 或 `.part.mp4`，不覆盖旧文件。 |

## 验证记录

### 0.10.2 网页录制、站点选择和默认时长

[发布包](https://github.com/zyc200156/live-downloader/releases/tag/v0.10.2-preview.1) · [源码](https://github.com/zyc200156/live-downloader/tree/516ba2958d9fae71ccc569c8760f92ec68e1f084) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49588920600) · [复测 #15](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7742360764)

- **复核**　Windows 构建通过 133 组检查，含安装、升级、卸载和剪贴板。重新下载 EXE、ZIP 与两份 SHA-256，核对 254 个源码文件、24 个包内文件和 15 项固定哈希。下载源码配合发布组件在本机通过 129 组。
- **上轮结果**　[0.10.1 复测](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7739033907)中，哔哩哔哩能登录并显示原画，HLS 在录制选项中收到 403，FLV 在开录时收到 403。匿名正常，选测项未测。新版仍需用本人有权录制的直播间复测。
- **模拟测试**　独立会话覆盖六站，检查连续解析、换场、拒绝访问与限流。哔哩哔哩的 HLS 清单、分片和 FLV 均检查相同的浏览器标识、去参数的房间来源、401、403、429 和站外跳转。六站和单站点文件导入共生成九段自制信号，均能解码。
- **实站范围**　虎牙和斗鱼的公开首页能拒绝未登录的访客。没有用真实账号扫码或录制。请在 [#15](https://github.com/zyc200156/live-downloader/issues/15) 记录 Windows 版本、软件版本、登录方式、档位、格式和失败阶段。请勿提供账号、直播间地址、媒体链接或登录截图。

### 0.10.1 登录跳转、站点确认和新入口

[发布包](https://github.com/zyc200156/live-downloader/releases/tag/v0.10.1-preview.1) · [源码](https://github.com/zyc200156/live-downloader/tree/bc15a1fd94b11a5cffed692b343df91d6b18e7c3) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49554304966) · [复测 #15](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7737578049)

- **复核**　Windows 构建通过 125 组检查，含安装、升级、卸载与剪贴板。重新下载 EXE、ZIP 和两份 SHA-256，核对 243 个源码文件、24 个包内文件和 15 项固定哈希。下载源码与发布组件在本机通过 121 组。
- **模拟测试**　覆盖哔哩哔哩扫码回跳、会话失效、同场画质和拒绝访问，快手及 TwitCasting 的主播与直播卡片，以及 YouTube 站点选择和 Firefox 文件的容器与分区检查。四个独立网页会话与单站点导入共录制七段自制信号，MKV 全部解码通过。
- **实站范围**　独立窗口分别打开哔哩哔哩、快手和 TwitCasting，均能识别未登录。真实账号复测记录见上方 0.10.2。

### 0.10.0 网页登录与多站点授权

[发布包](https://github.com/zyc200156/live-downloader/releases/tag/v0.10.0-preview.1) · [源码](https://github.com/zyc200156/live-downloader/tree/a3e11cdbe691f8a0e16c8fce97f0e10832bab80b) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49119219641) · [复测 #15](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7674125776)

- **复核**　Windows 构建通过 119 组检查，含安装、升级、卸载与剪贴板。重新下载 EXE、ZIP 和两份 SHA-256，核对 235 个源文件、24 个包内文件和 15 项固定哈希。用下载的源码和发布组件在本机跑完 115 组，逐项核对结果。
- **独立网页**　WebView2 使用本机模拟页，验证取消、缺少运行时、两个独立会话、并发刷新、跨站拦截、403 和退出。以自制信号分别录制并解码哔哩哔哩、抖音的 HLS 和 FLV，以及单站点导入的 HLS，五段 MKV 均可播放。
- **公开页**　独立窗口读取两个公开直播间，均取得标题、主播和封面。当时哔哩哔哩返回 2 个格式，抖音返回 8 个。未登录个人账号或录制真实直播。
- **人工反馈**　[抖音已测项通过](https://github.com/zyc200156/live-downloader/issues/15#issuecomment-7674518244)。哔哩哔哩扫码后回跳受阻，未能完成复测，其他站点的授权文本和文件未测。

### 0.9.1 HLS 首尾、录像命名和抖音刷新

[发布包](https://github.com/zyc200156/live-downloader/releases/tag/v0.9.1-preview.1) · [源码](https://github.com/zyc200156/live-downloader/tree/a80e962c3c599d2985a0cb060c1442ebdf0719bd) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49103512220)。GitHub 通过 109 组检查，含安装、升级、运行保护和卸载。重新下载并核对两份包及校验文件、219 个源码文件、21 个包内文件与 12 项组件哈希。本机用发布组件通过 105 组检查。

| 复测项 | 开发验证 | 便携版人工反馈 |
| --- | --- | --- |
| [HLS 短片 #8](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7671520014) | 自制 AVC、HEVC 分片从两个关键帧之间开始，视频比音频先结束。与 0.9.0 对照，首尾音画差从约 1.07 和 0.93 秒降至约 0.07 和 0.006 秒。只剩约 8 秒有效画面时，成片约 8 秒。 | [验证通过](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7672147322)。[哔哩哔哩原画 HLS，AVC、MKV，10 秒，PotPlayer](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7672019964)。 |
| [录像命名 #13](https://github.com/zyc200156/live-downloader/issues/13#issuecomment-7671520859) | 预览、单次选择、默认设置、历史与片段恢复。六路同名任务从不同位置开录，分别保存并重读历史。 | [验证通过](https://github.com/zyc200156/live-downloader/issues/13#issuecomment-7672020742)。哔哩哔哩单路可切换匿名和标题，成片文件名与预览一致，历史可打开，重启保留开关。 |
| [抖音刷新 #14](https://github.com/zyc200156/live-downloader/issues/14#issuecomment-7671521376) | 同一公开房间在约 6、17、37 分钟后均识别到原有的 8 个规格，与首次相比地址均有更新。用本机样例测试临时缺项、拒绝访问、清单失效、服务要求等待和换场。 | [验证通过](https://github.com/zyc200156/live-downloader/issues/14#issuecomment-7672021503)。未列出模式、间隔或分项结果。 |

六路自制信号每秒更新一次，三路 1080p AVC、三路 720p HEVC，均为 30 fps。限时 10 秒，MKV 与 MP4 成片为 9.984 至 10.018 秒，逐帧间隔不超过 34 毫秒。网页检查未用真实账号或请求实际直播音视频。实站授权与录制由持有权限的测试者复核。

### 0.9.0 授权录制、房间资料与历史管理

[0.9.0 便携版实测](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7670467988)已确认哔哩哔哩授权导入、房间资料、超清与原画能用。HLS 短片首尾有停顿。[抖音房间资料 #11](https://github.com/zyc200156/live-downloader/issues/11#issuecomment-7670468561)和[清除历史 #12](https://github.com/zyc200156/live-downloader/issues/12#issuecomment-7670466964)已通过人工验证。

[发布包](https://github.com/zyc200156/live-downloader/releases/tag/v0.9.0-preview.1) · [源码](https://github.com/zyc200156/live-downloader/tree/acacefb77eb0021f36521a7b928335eac6c68dcd) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49087989032)。GitHub 通过 96 组检查。重新下载 EXE、ZIP 和两份校验文件，验证 210 个源码文件、21 个包内文件、12 项组件哈希和程序版本。下载的源码与发布组件在本机通过 92 组检查。

- **哔哩哔哩**　按[实测格式表](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7668799025)构造样例。8 行在 0.8.2 合并为两项，新版保留两档画质的 HLS 和 FLV。验证虚构授权、媒体请求范围、拒绝提示和两种格式的成片解码。
- **任务卡**　用公开页面和封面核对显示资料。授权测试只用虚构数据，直播录制只用自制信号。实站效果以使用者复测为准。
- **历史**　验证取消、单条、批量、101 条跨屏全选、文件占用、恢复和重启。另用发布组件复测[并发场景](https://github.com/zyc200156/live-downloader/commit/97c92ca5d10151f5bf685fbe5b7ff19ccea5b08d)，确认期间两路录制完成，只清除了先前选中的一条，三个文件均能完整解码。此项在发布源码之外单独验证。

### 0.8.2 抖音直播复测

[人工验收通过](https://github.com/zyc200156/live-downloader/issues/10#issuecomment-7668548109)，测试者确认 0.8.2 的所有检查项通过，公开与授权模式均能解析。另提的[任务卡资料](https://github.com/zyc200156/live-downloader/issues/11)和[清除历史](https://github.com/zyc200156/live-downloader/issues/12)单独验收。

[下载与人工验收清单](https://github.com/zyc200156/live-downloader/issues/10#issuecomment-7668144815) · [源码](https://github.com/zyc200156/live-downloader/tree/5e07a10ce003fb2cf2745eb6e9f30828ec58d102) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49079048903)。GitHub 通过 84 组检查。重新下载并核对 EXE、ZIP 和两份校验文件，检查 196 个源码文件、21 个包内文件、12 项固定哈希和程序版本。使用下载的源码与发布组件，本机通过 80 组检查。

用同一份公开页面对照，0.8.0 无格式，0.8.2 显示 HLS 和 FLV 各 4 个。测试用虚构授权和本机信号模拟切换播放节点，检查开录复核、录制、解码、重定向及日志。未使用真实账号，未请求实际直播间的媒体。用发布组件离线试录 180p 和 360p，10 秒限时与手动停止共 4 份 MKV 均通过音视频解码。

[首次构建](https://github.com/zyc200156/live-downloader/actions/runs/49079048903/job/150969648907)在第三路复核时超时，[同一提交重跑](https://github.com/zyc200156/live-downloader/actions/runs/49079048903/job/150972487873)通过。本机三路并发连续 5 轮通过，原始超时原因未复现。[后续测试改动](https://github.com/zyc200156/live-downloader/commit/1784c25f7bdd0703c3d8e04c3184763b5db52df1)区分复核被拒和等待超时，已另测整批被拒、单路被拒和第三路延迟 32 秒。

### 0.8.1 授权文件复测

[下载与人工验收清单](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7667827152) · [源码](https://github.com/zyc200156/live-downloader/tree/d617f0bdf78036911fcd162d8b6b413fa6194f13) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49077878273)。GitHub 通过 81 组检查。重新下载并核对 EXE、ZIP 和两份校验文件，检查 195 个源码文件、21 个包内文件、12 项固定哈希和程序版本。使用下载的源码与发布组件，本机通过 77 组检查。

比较两版首次拖入、重复项和含引号的偏好记录，核对预览、勾选、取消、超时、替换与加密保存。授权测试只用虚构数据。

### 0.8.0 抖音直播间

[下载与人工验收清单](https://github.com/zyc200156/live-downloader/issues/10#issuecomment-7667303116) · [源码](https://github.com/zyc200156/live-downloader/tree/441cac27bce2b6e7d7c9013e4b0c2eaa66072eec) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49073992464)。GitHub 通过 77 组检查。重新下载并核对 EXE、ZIP 和两份校验文件，检查 191 个源码文件、21 个包内文件、12 项固定哈希和程序版本。使用下载的源码与发布组件，本机通过 73 组检查。

- **抖音直播**　以自制 HLS 和 FLV 验证开录复核、限时录制、MKV 解码、历史和授权隔离。用发布组件并行试录 180p 25 fps 和 360p 30 fps，10 秒限时和手动停止的四份成片均通过音画解码。公开网页只检查开播、下播和画质，未请求其媒体，真实录制待持有权限的使用者确认。
- **并发与更新**　三路录制单独复跑三次，另模拟第三路复核延迟 32 秒及测试中途失败，确认正常流程和失败清理。更新弹窗显示后新增占用，须再次确认才会安排更新。

### 0.7.1 账号授权与退出

[本轮人工反馈](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7667289660)确认列表内检查项通过，另报哔哩哔哩单站点 TXT 导入失败，并希望简化网页登录。#8 保持开放。

[下载与人工验收清单](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7666802861) · [源码](https://github.com/zyc200156/live-downloader/tree/a967b816602c4be16a23e0086177ddcd9c5cdd03) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49071031682)。GitHub 通过 69 组检查。重新下载并核对 EXE、ZIP 和两份校验文件，检查 182 个源码文件、21 个包内文件、12 项固定哈希和程序版本。使用下载的源码与发布组件，本机通过 65 组检查。在临时 Windows 桌面验证剪贴板、拒绝多行粘贴、闲置清理、批量退出和重启。授权测试均使用虚构数据，真实站点登录未测。

### 0.7.0 Windows 安装与组件更新

[人工验收通过](https://github.com/zyc200156/live-downloader/issues/9#issuecomment-7667288805)。测试者确认所有项目均通过，未另列具体版本与环境。

[下载与人工验收清单](https://github.com/zyc200156/live-downloader/issues/9#issuecomment-7666510312) · [源码](https://github.com/zyc200156/live-downloader/tree/bc197257469674f2606fb7b55f2dfe30574c7fac) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49069196688)。GitHub Windows Server 2025 临时环境通过 65 组检查，含中文安装目录、非空目录保护、快捷方式、模拟旧版 0.6.99 升级、同版本修复、运行保护、卸载和保留文件解码。已从发布页重下 EXE、ZIP 和两份校验文件，核对 180 个源码文件、21 个包内文件、12 项固定哈希和程序版本。用下载的源码和随包工具在 Windows 本机复跑 61 组全部通过。另测 yt-dlp 官方 2026.12.06 → 2026.12.12 更新、签名、重启和损坏回退。实际验证环境以测试者回复为准。

### 0.6.1 账号导入与进度条

[人工复测](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7666080632)已确认原检查项通过、间距合适。简化授权和退出体验的意见继续在 #8 处理。

[复测包、虚构样例和检查清单](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7665895839) · [源码](https://github.com/zyc200156/live-downloader/tree/8ecf1c97c94c391572dfd6b652b6f1170ca80014) · [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49065068040)。GitHub 通过 56 组检查，包含系统剪贴板的粘贴预览和取消。重新下载并核对 164 个源码文件、20 个包内文件和 11 项固定哈希，54 组本地回归通过。用虚构授权检查了导入、取消、替换和加密重启，并在 840 × 520 窗口和 175% 离屏渲染中核对进度条间距。真实站点未测。

### 0.6.0 账号管理与授权解析

[人工验证通过](https://github.com/zyc200156/live-downloader/issues/8#issuecomment-7665479424)，真实站点未测。

[验证包与 SHA-256](https://github.com/zyc200156/live-downloader/releases/tag/v0.6.0-preview.1)由 [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49016785138)生成。[本步源码](https://github.com/zyc200156/live-downloader/tree/f86b805ebee39021c988dc42440b82eb054b6c04)与[发布分支](https://github.com/zyc200156/live-downloader/blob/b28401ae0dcd26454cbe1f1c4342b0bb9b3ca289/.github/workflows/preview-windows.yml)仅相差发布工作流。GitHub 通过 54 组检查。重新下载后核对 ZIP、校验文件、20 个包内文件及 11 项固定哈希。用全新下载的源码和发布组件通过 53 组本地检查。

- **账号与文件**　验证取消、错误站点、匿名编号、加密记住、重新导入、重启、过期、移除和失败后保留旧授权。直接运行发布包，通过 Windows 文件选择器导入中文路径下的虚构文件。检查受限目录和文件权限、两类日志与历史。在本地包和发布包中各检查三次解析进程的实际参数，未出现链接或授权值。
- **三路同时录制**　本地构建使用两组不同的测试账号及一路公开信号。模拟另一窗口移除第一路授权，第二路自然过期，仅相应任务中断。第三路完成指定的 35 秒。两份保留片段和一份成片均通过音视频解码。
- **异常退出**　在授权解析期间中断测试进程后立即重启，共测试五次，覆盖解析器晚于窗口退出并回写文件的情况。自动清理后均未残留副本或工作子目录。另测并行读取、主动取消和文件被占用。
- **边界**　只用虚构授权、回环直播和模拟站点响应。Windows 桌面实测缩放 150%，另查最小窗口与 175% 离屏渲染。真实站点登录、会员权限和 2560 × 1600 实机 175% 缩放仍需人工确认。

### 0.5.0 日志与恢复

[日志与恢复已通过人工验收](https://github.com/zyc200156/live-downloader/issues/7#issuecomment-7657839909)，反馈未列出问题。测试版本、环境和站点未注明。以下为开发测试记录。

[验证包与 SHA-256](https://github.com/zyc200156/live-downloader/releases/tag/v0.5.0-preview.1)由 [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49009434370)生成。[本步源码](https://github.com/zyc200156/live-downloader/tree/6863bd30fb23f86536fc6056407b1a94c6581630)与[发布分支](https://github.com/zyc200156/live-downloader/blob/a0599f535a96a758d4a834c10fbdb059e0e97dfb/.github/workflows/preview-windows.yml)仅相差发布工作流。GitHub 通过 46 组检查。下载发布包后核对 SHA-256、包内 20 个文件和 11 项固定哈希。用重新下载的源码与包内组件通过 45 组本地检查。

- 在 150% 缩放下运行发布包，用本机信号实测短时和持续断线，通过 Windows 保存对话框导出筛选结果和完整脱敏日志，逐行核对预览和导出结果。分别在录制 MKV 和分片 MP4 时强制终止测试程序及子进程。重启后从历史将片段另存至其他目录，两份新 MKV 分别为 16.021 秒和 17.024 秒，均可完整解码，原片段 SHA-256 不变。
- **日志压力测试**　模拟 6 路各 4 小时的数据量，每 0.4 秒每路 12 行工具输出，每 10 秒增加一条进度。加速写入 2,600,641 行，导出过程中再追加 2,500 行。导出文件与打开预览时的 10,159 页逐行一致，六路各自的帧序号连续，未混入后续记录。
- 在与 0.4.0 相同的测试机上用本地构建同时录制三路 1080p 自制信号。稳定阶段采样 35 次，共 36.70 秒。程序和三个 FFmpeg 进程合计平均 CPU 占用 0.20%，工作集峰值 443.4 MiB，文件合计增长约 2.02 MiB/s。单独停止一路，再停止其余两路，三份成片均完整解码。
- 用测试链接、请求头和个人路径检查日志过滤，覆盖六路并发写入、分页、预览期间的新消息、取消和导出失败时保留旧文件。
- 中途截断 HLS 分片，再次获取后对比解码哈希。覆盖前缀改变、HTTP-FLV 返回错误范围、链接失效和单独停止正在重试的一路。录制中途关闭重试并保存，已启动任务仍按原设置重试，新任务首次断线即保留片段。
- 用截断的 MKV 和分片 MP4 检查恢复、完整解码和原文件不变。通过模拟写入错误与 FFmpeg 诊断检查磁盘空间不足，未填满实际磁盘。

### 0.4.0 多路与筛选

[0.4.0 已通过人工验收](https://github.com/zyc200156/live-downloader/issues/6#issuecomment-7656826903)，反馈未列出问题。验证环境、站点和并发路数未注明。以下数据来自开发测试。

[验证包与校验值](https://github.com/zyc200156/live-downloader/releases/tag/v0.4.0-preview.1)由 [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/49002431689)生成。[本步源码](https://github.com/zyc200156/live-downloader/tree/8ed8719163bd6792cf7c3be23800076e4d7ac0e3)和[发布分支](https://github.com/zyc200156/live-downloader/blob/d35a10d8e55af08817e7f9edaa7558203a6e4a7a/.github/workflows/preview-windows.yml)只相差发布工作流。GitHub 通过 31 组检查。重新下载 ZIP，核对 SHA-256、包内 20 个文件及 11 项固定哈希。使用发布组件和全新下载的源码通过 30 组本地检查。

- **三路负载**　Windows 11 x64（26300），Core Ultra 9 290HX Plus（24 个逻辑处理器），物理内存 15.4 GiB。自制 H.264 / AAC，1080p、59.94 fps，每路 TS 约 5.83 Mbit/s。三个回环源实时推送，同时录制为 MKV。
- **采样结果**　启动稳定后，统计桌面程序和 3 个 FFmpeg 进程，约每秒一次，共 35 次、36.44 秒。按 24 个逻辑处理器折算，CPU 占用平均 0.16%，采样峰值 0.63%。工作集之和平均 428.9 MiB，峰值 432.6 MiB。三份文件合计每秒增长约 2.00 MiB。不含供流、解析和事后解码进程，外网和不同设备的表现会有差异。
- **六路故障隔离**　录制核心同时处理六路高清样例时拒绝第七路。一路分片返回 404 后保留已有片段，其余五路继续。手动启动第七路复用空出的名额。六份正常成片均完整解码，同名文件未覆盖，各路句柄均已释放。
- **三路实录**　先录两路，切换临时目录后提高上限再启动第三路。核对原目录不变、单路停止、全部停止、成片解码及历史。另测三路从头录到下播，均为约 90 秒。Mux 与哔哩哔哩公开样本仅测试解析。
- **音轨探测**　部分 HLS 首段只有视频。FFmpeg 的输入探测预算改为 3 秒、4 MiB。额外构造 AAC 延后约 1.72 秒的 H.264 / TS 样例，核对分片 MP4 的音视频、时长和首帧。修正后本机连续 10 轮录制链路检查通过。
- **批量预览**　按需显示可见行和少量缓存，确认时应用全部匹配项。200 个任务的测试覆盖滚到末行、跨屏应用和最小窗口。检查了 840 × 520 布局和 175% 渲染。实际显示和播放效果取决于显示器、直播源与本机播放器。

### 0.3.1 输入框菜单

[中文右键菜单已通过人工验收](https://github.com/zyc200156/live-downloader/issues/5#issuecomment-7657838760)，反馈未列出问题。未注明复测使用的版本及环境。

[验证包及校验值](https://github.com/zyc200156/live-downloader/releases/tag/v0.3.1-preview.1)由 [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/48998623288)生成。[发布分支](https://github.com/zyc200156/live-downloader/blob/791295770da8bc3b3f9aed1bd71db54ef441abfe/.github/workflows/preview-windows.yml)相对[补丁源码](https://github.com/zyc200156/live-downloader/commit/ab88683a1ac6c56f47cad355d08ff9a1c423d720)仅增加发布工作流。23 组检查通过，包含 Windows 剪贴板实测。

「添加直播」与「修改链接」、指定时长和临时目录使用同一套中文右键菜单。剪切、复制、粘贴沿用 WPF 编辑命令，快捷键为 `Ctrl+X`、`Ctrl+C`、`Ctrl+V`。只读目录只允许复制选中的文字。

### 0.3.0 单路录制

[验证包与校验值](https://github.com/zyc200156/live-downloader/releases/tag/v0.3.0-preview.1)由 [Windows 构建](https://github.com/zyc200156/live-downloader/actions/runs/48994284126)生成。[发布分支](https://github.com/zyc200156/live-downloader/blob/8878c691d811525b4aaca511c320cde52fce215a/.github/workflows/preview-windows.yml)相对[本步源码](https://github.com/zyc200156/live-downloader/commit/edca2ee69bc65dff36d07a5214046df692554b4d)仅增加发布工作流。

- [0.3.0 已通过人工验收](https://github.com/zyc200156/live-downloader/issues/3#issuecomment-7655589731)，覆盖从头、从当前、限时、下播、停止与退出、目录、历史和实际直播。[右键菜单中文化](https://github.com/zyc200156/live-downloader/issues/5#issuecomment-7657838760)已单独验收。
- GitHub 构建和干净源码配合发布包组件均通过 21 组测试。重新下载 ZIP 后核对 SHA-256，运行包内 EXE 验证文件夹选择、两种起点、指定时长、停止确认和录制历史。
- 自制 1080p 59.94 fps H.264 / AAC 信号覆盖 TS、分片 MP4 和 HTTP-FLV。检查首帧和完整解码，并验证滑动清单中的独立音轨与断流时的片段保留。
- Mux 与哔哩哔哩公开样本只做解析和开录前检查。本次均可从当前开始，音频编码信息不足时使用 MKV。不同站点、播放器与实际屏幕缩放需人工验证。

## 本机数据

- **网页登录**　应用使用 `%LOCALAPPDATA%\LiveDownloader\WebSessions\` 下随机命名的独立 InPrivate 配置，不读取日常浏览器。退出时[请求 WebView2 删除该配置](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2profile.delete)。运行时的公共文件可能保留。无需向他人提供此目录。
- 只在勾选记住时，将站点授权用 [Windows DPAPI CurrentUser](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope?view=windowsdesktop-10.0) 加密，保存在 `%LOCALAPPDATA%\LiveDownloader\accounts\`。同一 Windows 用户下的其他程序仍可能访问数据。请勿共享 Windows 账号，原始授权文件由自己保管。
- [yt-dlp 可能回写授权文件](https://github.com/yt-dlp/yt-dlp#filesystem-options)。用已导入的授权调用 yt-dlp 时，应用在 `accounts\transient\` 下的[受限目录](https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemaclextensions.createdirectory?view=net-10.0)创建临时明文副本。命令行只传固定相对文件名。进程结束后删除副本，异常退出后下次启动补清，跳过其他在用副本，若有仍在退出的解析器，每 5 秒复查，待释放后自动补清。若清理失败，请退出全部窗口，检查本地目录权限再启动。

- `%LOCALAPPDATA%\LiveDownloader\preferences.json` 保存默认目录、分辨率、封装、并发上限、断线重试和授权录像命名开关。`history\` 逐项保存标题、规格、结果、时间和本地文件位置。损坏条目会跳过并提示。早期版本的设置可继续使用。
- 开录前在历史目录创建独占的 `.pending` 记录，历史保存成功后移除。重启时根据遗留记录查找片段或已经校验改名的文件，跳过其他窗口仍在使用的记录。
- 未导出的会话日志只在内存中，关闭窗口后清空。不保存输入链接、临时目录偏好、请求头或未处理的解析器输出。直播链接经标准输入传给 yt-dlp。选中媒体由应用读取，经管道送入 FFmpeg，不将媒体链接写进命令行。分享截图时遮盖本地路径与账号。

## 从源码构建

验证人员直接使用安装包或便携版即可。开发机使用 Windows x64、PowerShell 7.2+、[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)（见 [global.json](../global.json)）和 [MSYS2 UCRT64](https://www.msys2.org/)。在 MSYS2 中安装 `make mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-nasm`。在仓库根目录用 PowerShell 运行以下命令。

```powershell
./build/Publish.ps1
```

[发布脚本](../build/Publish.ps1)校验上游文件，按 [ffmpeg.sh](../build/ffmpeg.sh) 编译未修改的 FFmpeg 源码，内嵌本次二进制 SHA-256，生成测试流，运行测试并自包含发布。通过固定 SHA-256 和编译器签名验证 [Tools.InnoSetup](https://www.nuget.org/packages/Tools.InnoSetup/7.1.1)，使用临时解压的工具构建中文安装包。输出目录 `.artifacts` 包含 `LiveDownloader-<版本>-win-x64.zip`、`LiveDownloader-<版本>-Setup-x64.exe` 和对应的 `.sha256`。随包附 FFmpeg 源码、构建参数和[第三方声明](../build/SOURCES.txt)。

MSYS2 安装在其他位置时传入 `-MsysBash <bash.exe 路径>`。复用自己按同一脚本编译的可信源码目录时可传 `-MediaDirectory <ffmpeg-9.1 目录>`。依赖准备好后，可单独运行应用或测试。

```powershell
dotnet run --project src/LiveDownloader.App
dotnet run --project tests/LiveDownloader.Tests -c Release -- --tool .build-cache/yt-dlp.exe --media-tools .build-cache --new-parser .build-cache/yt-dlp-2026.12.12-test.exe
```

| 检查 | 覆盖范围 |
| --- | --- |
| [安装验证](../build/Test-Installer.ps1) | 发布脚本追加 `-TestInstaller`，只在一次性 GitHub 托管 Windows 运行器执行。检查自选路径、升级、快捷方式、正在运行的进程、卸载和录像。 |
| [抖音](../tests/LiveDownloader.Tests/DouyinChecks.cs) | 网页状态、分享链接、档位、[本机录制与权限隔离](../tests/LiveDownloader.Tests/DouyinChecks.Network.cs)、[窗口和离线样例](../tests/LiveDownloader.Tests/DouyinChecks.Window.cs)。追加 `--douyin-only` 可单独运行。 |
| [哔哩哔哩](../tests/LiveDownloader.Tests/BilibiliLiveChecks.cs) | 公开与授权格式、房间资料、切换账号、拒绝提示和[自制信号录制解码](../tests/LiveDownloader.Tests/BilibiliLiveChecks.Playback.cs)。追加 `--bilibili-only` 可单独运行。 |
| [历史清除](../tests/LiveDownloader.Tests/HistoryClearChecks.cs) | 单条和多选、取消、101 条跨屏全选、占用与重启。[并发录制测试](../tests/LiveDownloader.Tests/HistoryRecordingChecks.cs)在确认期间完成两路录制，检查账号、历史与原文件。追加 `--history-only` 可单独运行。 |
| [组件更新](../tests/LiveDownloader.Tests/UpdateChecks.cs) | 签名、文件哈希、真实程序自检、双窗口互斥、取消、回退和重启。[窗口测试](../tests/LiveDownloader.Tests/UpdateWindowChecks.cs)覆盖检查、空闲等待和进度。追加 `--updates-only` 可单独运行。 |
| [核心与任务队列](../tests/LiveDownloader.Tests) | 输入校验、错误脱敏、设置损坏、目录失效、格式选择、并发解析、重复、取消、重试和过期结果 |
| [网页登录](../tests/LiveDownloader.Tests/WebSessionChecks.Window.cs) | `--web-only` 使用本地模拟页面和 WebView2，覆盖六个独立会话、站点选择、登录跳转、取消、权限拒绝和组件缺失。附带 `--media-tools` 运行九次合成音视频录制和解码。 |
| [默认录制时长](../tests/LiveDownloader.Tests/DurationChecks.cs) | `--duration-only` 检查升级默认值、输入边界、保存、单路和批量录制及底部目录按钮。 |
| [多站点](../tests/LiveDownloader.Tests/WebsiteChecks.cs) | `--sites-only` 核对公共后缀、国际化域名、授权范围、重启、卡片与退出。 |
| [账号核心](../tests/LiveDownloader.Tests/AccountChecks.cs) | 文件和域名校验、加密与重启、跨窗口替换、并行授权、录制解码、临时副本清理。[窗口测试](../tests/LiveDownloader.Tests/AccountWindowChecks.cs)覆盖添加、编辑、过期、移除和历史。追加 `--accounts-only` 可单独运行。 |
| [录制链路](../tests/LiveDownloader.Tests/RecordingChecks.cs) | [分片首尾逐帧核对](../tests/LiveDownloader.Tests/HlsBoundaryChecks.cs)、自制 HLS、HTTP-FLV、独立音轨、TS、分片 MP4、起点首帧比对、限时、下播、手动停止、断流、过期起点和完整解码 |
| [窗口操作](../tests/LiveDownloader.Tests/RecordingWindowChecks.cs) | 在独立临时目录验证录制、目录锁定、停止、关闭和重启。传入 `--snapshots <目录>` 可输出布局图。 |
| [批量筛选](../tests/LiveDownloader.Tests/BatchChecks.cs) | 旧版设置迁移、上限、未知与小数帧率、未匹配保留、取消及过期预览 |
| [多路窗口](../tests/LiveDownloader.Tests/MultiWindowChecks.cs) | 模拟 6 路，检查复核失败、名额变更、故障隔离和退出。 |
| [三路实录](../tests/LiveDownloader.Tests/MultiSignalChecks.cs) | 使用随包工具解析 3 路本机直播，验证画质、并发、目录隔离、停止范围、完整解码与句柄释放。追加 `--multi-signal-only` 可单独运行。复核结束但无法开录时立即报告界面提示。失败时输出各路状态，停止录制后再清理测试目录。 |
| [日志与导出](../tests/LiveDownloader.Tests/LogChecks.cs) | [窗口筛选与预览](../tests/LiveDownloader.Tests/LogWindowChecks.cs)、并发顺序、敏感字段、UTF-8 与保存失败 |
| [断线与恢复](../tests/LiveDownloader.Tests/RetryChecks.cs) | [异常退出记录与片段恢复](../tests/LiveDownloader.Tests/RecoveryChecks.cs)、[窗口断线演练](../tests/LiveDownloader.Tests/OutageWindowChecks.cs)、网络重试、字节范围与成片解码 |
| [输入框菜单](../tests/LiveDownloader.Tests/MenuChecks.cs) | 默认检查中文文案、快捷键提示、选区、命令目标和只读状态。仅在临时测试机上给发布脚本加 `-TestClipboard` 测试真实剪切、复制和粘贴，该选项会覆盖剪贴板。 |
| 联网抽测 | 追加 `--live-file <文本文件>`，每行一个已获授权的公开地址，至少一条正在直播。只检查解析，样本与截图保留在仓库外。 |

[账号模块](../src/LiveDownloader.Core/Accounts)负责校验、授权存取和临时文件管理。[录制核心](../src/LiveDownloader.Core/Recording)负责清单、重试、校验、历史和恢复。[日志模块](../src/LiveDownloader.Core/Logging)负责字段筛选、顺序、压缩分页和导出。[桌面端](../src/LiveDownloader.App)的 `ViewModels` 管理任务、录制和设置，`Views` 负责交互。
