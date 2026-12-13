# 账号授权与退出

[首页](../README.md) · [本机测试](windows.md#先用本机信号试录) · [反馈 #8](https://github.com/zyc200156/live-downloader/issues/8)

公开直播优先选「仅公开内容」。若平台要求登录，请先确认有权访问和录制。只在自己的 Windows 用户下操作。请勿把密码、登录二维码、授权值、文件或私密链接发到 Issue。

## 选择方式

| 使用场景 | 操作 |
| --- | --- |
| 只想试录 | 在「账号管理」创建测试账号，按 `Ctrl+N` 选该编号，点「添加测试直播」。无需真实站点信息。 |
| 哔哩哔哩直播，有本人授权的 SESSDATA | 点「导入账号 → 哔哩哔哩 · SESSDATA」，在遮蔽框输入单个值或带 `SESSDATA=` 前缀的值。保留原编码，不填整段 Cookie。只用于 `live.bilibili.com` 和 `api.live.bilibili.com` 的 HTTPS 请求，不可勾选记住。 |
| 已有单站点授权文本 | 在「授权文本或文件」点「粘贴授权」，核对自动识别的平台。注意系统剪贴板历史和跨设备同步，程序不会清除系统剪贴板。 |
| 只有授权文件 | 在账号页拖入单个 TXT 或 JSON，或点「授权文本或文件 → 选择文件」。点击确认后才导入。 |

**直接用于本次任务**　在添加或修改直播时点「导入账号 → 导入并选用」，会保留已填链接。按 Esc 放弃导入，原选择不变。导入只检查本地格式。站点可能要求额外验证、拒绝访问或已使登录失效。请勿反复重试受限内容。

### 文件如何准备

1. 使用你已信任且获准使用的授权管理工具。仅当工具提供单站点导出时，选择「导出 → 仅当前站点」或等效范围。不要安装来路不明的扩展。若只能导出全部网站，请取消。
2. 只保留对应平台的必要授权，每次选择 `bilibili.com`、`douyin.com` 或 `youtube.com` 中的一个平台。选择 [Netscape TXT](https://curl.se/docs/http-cookies.html) 或 [Cookie JSON](https://developer.chrome.com/docs/extensions/reference/api/cookies#type-Cookie)。保存到本人可读的本机非同步目录。UTF-8，最多 256 KiB、256 条，不接受分区记录或混合站点。
3. 拖入并核对平台。导入后妥善处理原文件，本机退出不会删除它。请不要通过聊天、邮件或云盘传递授权。

以下为**虚构格式样例**，可粘贴到「授权文本或文件」检查预览后取消，不提供任何站点访问权。JSON 接受数组或 `cookies` 数组对象，可附 `hostOnly`、`session` 和以秒计的 `expirationDate` 或 `expires`。

```json
[{"domain":"live.bilibili.com","path":"/","name":"LD_DEMO","value":"demo-only","hostOnly":true,"session":true}]
```

### 登录范围

- 应用不收集密码，不访问 Firefox、Chrome 或 Edge 已有配置，也不自动把网页登录状态转给录制工具。账号权限必须由本人明确选择。
- [哔哩哔哩直播提取器](https://github.com/yt-dlp/yt-dlp/blob/2026.12.06/yt_dlp/extractor/bilibili.py)使用直播相关主机。SESSDATA 是否足够取决于站点实际响应。没有授权值时请使用已获许可的单站点导入或公开模式。
- [抖音直播](douyin.md)需要完整数字房间链接。只在对应房间读取网页时附带本人明确选用的授权，不向短链或媒体节点提供。网页没有提供可录制媒体时不再继续。
- [yt-dlp 的 YouTube 登录说明](https://github.com/yt-dlp/yt-dlp/wiki/Extractors#logging-in-with-oauth)指出 OAuth 登录已不可用。[Google 授权政策](https://developers.google.com/identity/protocols/oauth2/policies)也限制内嵌浏览器授权。此版保留 YouTube 单站点文本或文件导入。

## 自动与手动退出

- **待确认**　取消、切换方式、退出窗口或闲置 5 分钟将清空待导入内容。
- **仅本次使用**　临时站点授权在程序关闭、授权过期或闲置 30 分钟后移除。解析、复核、录制期间不因闲置打断任务，站点主动失效仍可能中断。测试账号遵循创建时选择的有效期。
- **本机记住**　文件或授权文本可勾选记住。此选项会保留当前用户的加密副本，直到明确移除或替换。解析时会短暂创建受限明文副本，详见[本机数据](windows.md#本机数据)。
- **退出**　在账号行点「退出」，多个账号时也可选「全部退出本机」。确认后清除列表内相应本机授权，关联任务须重新选择账号。保留原始授权文件、历史和录像。若有任务正在使用，请等待或先停止相关任务。
- **站点端注销**　本机退出不影响浏览器和平台上的会话。需要在网站登出或撤销权限时，请使用平台自身的账号安全设置。
