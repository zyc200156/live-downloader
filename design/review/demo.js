// Fictional fixtures for the offline review. Never store input URLs, tokens or file contents.
const catalog = [
  {
    title: '落日声场 · 夏夜音乐节现场',
    station: 'ECHO Live',
    site: '哔哩哔哩',
    formats: ['1080p · 60 fps', '1080p · 30 fps', '720p · 30 fps'],
    rewind: false,
  },
  {
    title: '落基山脉 4K｜班夫国家公园慢直播',
    station: 'Wild North',
    site: 'YouTube',
    formats: ['2160p · 30 fps', '1440p · 30 fps', '1080p · 30 fps'],
    rewind: false,
  },
  {
    title: '东京夜行 · 雨中的涩谷十字路口',
    station: 'City Walker',
    site: 'YouTube',
    formats: ['1080p · 60 fps', '1080p · 30 fps', '720p · 30 fps'],
    rewind: true,
  },
  {
    title: '午后黑胶电台｜Lo-fi & Jazz',
    station: '一杯拿铁',
    site: '哔哩哔哩',
    formats: ['1080p · 30 fps', '720p · 30 fps', '480p · 30 fps'],
    rewind: false,
  },
];
// The Windows preview supplies an existing local folder. The browser uses fixtures only.
const previewRoot = document.querySelector('meta[name="preview-root"]')?.content;
const desktop = previewRoot && window.chrome?.webview;
let temporaryDirectory = '';
const currentDirectory = () => temporaryDirectory || preferences.directory;
const preferences = {
  directory: desktop ? previewRoot : 'D:\\Videos\\Live Downloader',
  quality: '最高可用',
  format: 'MKV',
  concurrent: 4,
  retry: true,
  confirmFolder: false,
};
let nextId = 0;
function createTask(cover, overrides = {}) {
  const source = catalog[cover];
  const quality = source.formats.find((x) => x.startsWith(preferences.quality)) || source.formats[0];
  return {
    ...source,
    id: ++nextId,
    cover,
    quality,
    container: preferences.format,
    folder: currentDirectory(),
    running: false,
    fromStart: false,
    limit: 0,
    elapsed: 0,
    speed: [3.24, 6.18, 2.71, 1.65][cover],
    ...overrides,
  };
}
const tasks = [
  createTask(0, { running: true, elapsed: 2538, fromStart: false, limit: 5400 }),
  createTask(1, { running: true, elapsed: 1096 }),
  createTask(2),
  createTask(3),
];
const historyRows = [
  createTask(2, { elapsed: 3681, day: '今天', time: '15:42', saved: true }),
  createTask(3, { elapsed: 1800, day: '今天', time: '13:20', saved: true }),
  createTask(0, { elapsed: 5902, day: '昨天', time: '20:30', saved: true }),
  createTask(1, { elapsed: 475, day: '昨天', time: '09:12', saved: false }),
];
const accounts = [
  { site: '哔哩哔哩', nickname: 'Echo •••• 08', valid: true },
  { site: 'YouTube', nickname: 'North •••• 27', valid: false },
];
let lastDemoAccount = accounts.length;
const logs = [
  ['19:16:40', 'INFO', '系统', '录制服务已就绪，最大并发数 4'],
  ['19:16:41', 'INFO', '解析', 'yt-dlp --dump-single-json --skip-download [链接已隐藏]'],
  ['19:16:42', 'OK', '解析', '已获取 4 场直播，解析出 12 个可用格式'],
  ['19:16:44', 'INFO', '任务 01', '从当前时刻录制，时长上限 01:30:00'],
  ['19:16:44', 'CMD', '任务 01', 'ffmpeg -i [媒体流] -t 5400 -c copy [输出目录]/01.part.mkv'],
  ['19:16:45', 'OK', '任务 01', '开始录制  ·  1920 × 1080  ·  60 fps  ·  MKV'],
  ['19:40:42', 'WARN', '任务 02', '直播源不支持从头录制，仅可从当前开始'],
  ['19:40:46', 'CMD', '任务 02', 'ffmpeg -i [媒体流] -c copy [输出目录]/02.part.mkv'],
  ['19:40:47', 'OK', '任务 02', '开始录制  ·  3840 × 2160  ·  30 fps  ·  MKV'],
  ['19:44:22', 'INFO', '任务 01', '已写入 00:27:38  ·  5.25 GB'],
  ['19:47:19', 'INFO', '任务 02', '已写入 00:06:33  ·  2.37 GB'],
  ['19:58:52', 'INFO', '系统', '磁盘空间充足，剩余 326.4 GB'],
  ['19:59:02', 'OK', '系统', '2 路录制中，2 路待录制'],
];
const pad = (n) => String(n).padStart(2, '0');
const duration = (s) => [Math.floor(s / 3600), Math.floor(s / 60) % 60, s % 60].map(pad).join(':');
// Keep user actions chronological relative to the preloaded sample events.
const now = () => duration((19 * 3600 + 59 * 60 + 2 + Math.floor(performance.now() / 1000)) % 86400);
const size = (t) => ((t.elapsed * t.speed) / 1024).toFixed(2) + ' GB';
const running = () => tasks.filter((t) => t.running);
const waiting = () => tasks.filter((t) => !t.running);
function recordLog(t, message, output = []) {
  const time = now();
  const source = t ? '任务 ' + pad(t.id) : '系统';
  logs.push([time, 'INFO', source, message]);
  rawLines.push(`[${time}] [${source}] [app] ${message}`);
  for (const line of output) rawLines.push(`[${time}] [${source}] ${line}`);
}
function start(t) {
  if (t.running || running().length >= preferences.concurrent) return false;
  t.running = true;
  // Capture the destination once per recording. Session changes do not move active files.
  t.folder = currentDirectory();
  recordLog(t, '开始模拟录制  ·  ' + t.quality, [
    '[cmd] ' + ffmpegCommand(t),
    '[ffmpeg:stderr] Stream mapping:',
    '[ffmpeg:stderr]   Stream #0:0 -> #0:0 (copy)',
    '[ffmpeg:stderr]   Stream #0:1 -> #0:1 (copy)',
  ]);
  return true;
}
function finish(t, reason) {
  if (!t.running) return;
  tasks.splice(tasks.indexOf(t), 1);
  historyRows.unshift({ ...t, running: false, saved: true, day: '今天', time: now().slice(0, 5) });
  recordLog(t, reason + '，已转入录制历史', [
    '[ffmpeg:stderr] time=' + duration(t.elapsed) + ' size=' + size(t),
    '[ffmpeg:process] exit code 0',
  ]);
  resumeUpdateWhenIdle();
}
function findFormat(task, resolution, frameRate) {
  return task.formats.find(
    (f) =>
      (!resolution || f.startsWith(resolution + 'p')) &&
      (!frameRate || f.endsWith('· ' + frameRate + ' fps')),
  );
}
function applyFilter(resolution, frameRate) {
  let count = 0;
  for (const task of waiting()) {
    const match = findFormat(task, resolution, frameRate);
    task.unmatched = !match;
    if (match) {
      task.quality = match;
      count++;
    }
  }
  return count;
}
