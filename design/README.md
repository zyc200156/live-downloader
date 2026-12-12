# Live Downloader · 界面评审

[Issue #1](https://github.com/zyc200156/live-downloader/issues/1) 正在收集对界面、快捷方式图标和开发方案的意见。

解压后用 Edge 或 Chrome 打开 [review/index.html](review/index.html)。所有页面使用模拟数据，刷新即可重置。可导出示例日志，录制、登录和安装仅演示交互。请勿输入真实凭据。

![两路录制中、两路待录制的任务页](screens/01-tasks.webp)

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
