// Both views contain synthetic data. Never append URLs, user paths or account input.
// The raw fixture preserves the order and multi-line structure of tool output.
function ffmpegCommand(task) {
  const limit = task.limit ? ' -t ' + task.limit : '';
  return `ffmpeg -i [媒体流]${limit} -c copy [输出目录]/${pad(task.id)}.part.${task.container.toLowerCase()}`;
}

const rawLines = [
  '[19:16:40] [app] Live Downloader · simulated session',
  '[19:16:41] [cmd] yt-dlp --dump-single-json --skip-download [链接已隐藏]',
  '[19:16:41] [yt-dlp:stderr] [generic] Extracting URL: [链接已隐藏]',
  '[19:16:42] [yt-dlp:stdout] {"live_status":"is_live","width":1920,"height":1080,"fps":60}',
  '[19:16:42] [yt-dlp:process] exit code 0',
  '[19:16:44] [任务 01] [cmd] ' + ffmpegCommand(tasks[0]),
  '[19:16:44] [任务 01] [ffmpeg:stderr] Input #0, hls, from [媒体流]:',
  '[19:16:44] [任务 01] [ffmpeg:stderr]   Stream #0:0: Video: h264, yuv420p, 1920x1080, 60 fps',
  '[19:16:44] [任务 01] [ffmpeg:stderr]   Stream #0:1: Audio: aac, 48000 Hz, stereo',
  '[19:16:45] [任务 01] [ffmpeg:stderr] Stream mapping:',
  '[19:16:45] [任务 01] [ffmpeg:stderr]   Stream #0:0 -> #0:0 (copy)',
  '[19:16:45] [任务 01] [ffmpeg:stderr]   Stream #0:1 -> #0:1 (copy)',
  '[19:40:42] [任务 02] [yt-dlp:stderr] WARNING: Live stream cannot be downloaded from the start',
  '[19:40:46] [任务 02] [cmd] ' + ffmpegCommand(tasks[1]),
  '[19:40:47] [任务 02] [ffmpeg:stderr]   Stream #0:0: Video: vp9, yuv420p, 3840x2160, 30 fps',
  '[19:44:22] [任务 01] [ffmpeg:stderr] frame=99480 fps=60 time=00:27:38.00 speed=1.00x',
  '[19:47:19] [任务 02] [ffmpeg:stderr] frame=11790 fps=30 time=00:06:33.00 speed=1.00x',
  '[19:58:52] [app] free=326.4GB',
  '[19:59:02] [app] recording=2 waiting=2',
];

function saveLog(lines, raw) {
  const text = lines.join('\r\n') + '\r\n';
  if (desktop) {
    desktop.postMessage({ action: raw ? 'save-raw' : 'save-filtered', text });
    return;
  }
  const a = document.createElement('a');
  a.href = URL.createObjectURL(new Blob(['\ufeff', text], { type: 'text/plain;charset=utf-8' }));
  a.download = raw ? 'Live-Downloader-raw.log' : 'Live-Downloader-demo.log';
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1500);
  toast('已导出 ' + lines.length + ' 行' + (raw ? '原始' : '筛选') + '日志');
}

function exportLog() {
  const rows = logRows();
  if (!rows.length) return toast('没有可导出的日志');
  saveLog(
    rows.map((row) => row.join('\t')),
    false,
  );
}

function confirmRawLog() {
  const snapshot = [...rawLines];
  dialog(
    '导出原始日志',
    `
    <div class="raw-summary">${icon('square-terminal', 22)}<div>
      <b>整个会话 · ${snapshot.length} 行</b>
      <p>包含命令、标准输出和错误输出，不受当前搜索或日志级别限制。</p>
    </div></div>
    <pre class="raw-preview" tabindex="0" aria-label="原始日志预览">${esc(snapshot.join('\n'))}</pre>
    ${note('此预览使用模拟日志，已隐藏链接、凭据和个人路径。分享前请再次检查内容。')}`,
    '确认导出',
    () => saveLog(snapshot, true),
  );
}
