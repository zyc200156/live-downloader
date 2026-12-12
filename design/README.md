# Live Downloader · 界面评审

[Issue #1 已通过人工评审](https://github.com/zyc200156/live-downloader/issues/1#issuecomment-7652586258)。这里保留评审时的交互原型、22 张效果图和快捷方式图标。正式版行为见[产品需求](../docs/requirements.md)。

[下载 Windows 11 x64 验证包 03](https://raw.githubusercontent.com/zyc200156/live-downloader/8c87507651aa8e080f6664012dd7fe0bef707229/artifacts/LiveDownloader-Preview-win-x64.zip) · [SHA-256](https://raw.githubusercontent.com/zyc200156/live-downloader/8c87507651aa8e080f6664012dd7fe0bef707229/artifacts/LiveDownloader-Preview-win-x64.zip.sha256) · [验证步骤](https://github.com/zyc200156/live-downloader/issues/1#issuecomment-7652450694)

完整解压后打开 `LiveDownloader.Preview.exe`，可用文件资源管理器检查目录切换。也可用 Chrome 或 Edge 打开包内的 `Preview.html` 或源码中的 [review/index.html](review/index.html)，浏览器会显示模拟文件夹。

两版都可导出示例日志。直播、账号和安装仅演示交互，请勿输入真实凭据。退出后临时目录失效。

![两路录制中、两路待录制的任务页](screens/01-tasks.webp)

## 保存位置与日志

| 浏览器中的文件夹预览 | 临时目录设置 |
| --- | --- |
| ![仅展示当前目录下的模拟文件](screens/01b-folder.webp) | ![为本次会话另选保存目录](screens/01c-temporary.webp) |
| **临时目录生效，可恢复默认** | **导出前预览原始日志** |
| ![录制开始时锁定保存位置，切换目录不会移动正在录制的文件](screens/01d-session.webp) | ![工具输出按原有顺序保留，隐藏敏感值](screens/08b-raw.webp) |

普通日志按当前条件筛选。原始日志覆盖整个模拟会话，包含命令、标准输出和错误输出。

## yt-dlp 更新

进入「偏好设置 → yt-dlp 更新」检查稳定版。无录制时可立即更新。有录制时可选择空闲时更新，等待期间可取消。预览仅模拟版本变化，不联网下载或替换组件。

| 新版本与更新时机 | 录制中的等待提示 |
| --- | --- |
| ![版本对比和空闲时更新](screens/11b-available.webp) | ![等待最后一路停止，允许取消](screens/11c-waiting.webp) |
| **更新进度** | **更新完成** |
| ![模拟下载、验证和切换](screens/11d-installing.webp) | ![更新后显示当前版本](screens/11e-complete.webp) |

## 录制操作

| 添加直播 | 批量筛选 |
| --- | --- |
| ![批量粘贴链接与选择解析账号](screens/02-add.webp) | ![核对匹配项与保留项](screens/04-filter.webp) |
| **支持回看，可从头限时录制** | **不支持回看，只能从当前开始** |
| ![从头录制一小时三十分](screens/03-options.webp) | ![开播片段不可用](screens/03b-live-only.webp) |
| **停止单路** | **取消全部录制** |
| ![确认停止指定直播](screens/05-stop.webp) | ![列出全部受影响的直播](screens/06-cancel.webp) |

## 管理与安装

| 录制历史 | 运行日志 |
| --- | --- |
| ![成片和未完成片段](screens/07-history.webp) | ![脱敏命令及筛选导出](screens/08-logs.webp) |
| **账号管理** | **导入账号** |
| ![账号状态与移除](screens/09-accounts.webp) | ![仅本次使用或在本机记住](screens/10-import.webp) |
| **偏好设置** | **自选安装目录** |
| ![默认目录、分辨率与并发上限](screens/11-settings.webp) | ![安装位置与快捷方式](screens/12-setup.webp) |
| **模拟安装完成** | **快捷方式图标** |
| ![安装完成](screens/12b-finish.webp) | <img src="icon/live-downloader.png" width="96" alt="直播信号与下载箭头"> <br> [Windows ICO](icon/live-downloader.ico) · [SVG](icon/live-downloader.svg) · [PNG](icon/live-downloader.png) |

示例封面由 AI 生成。界面线性图标使用 [Lucide](review/LICENSE-lucide.txt)。站点和画质仅作演示，实际支持范围待实测。

## 重新构建原型

在 Windows x64 上，从仓库根目录运行 `.\design\windows\build.ps1`。脚本用系统 .NET Framework 编译器构建 WinForms 外壳，下载并校验固定版本的 WebView2 SDK，将独立 HTML、EXE、配套文件和许可打包到 `design/windows/out/`。本地已有对应的 NuGet 包时可用 `-SdkArchive` 指定其路径。
