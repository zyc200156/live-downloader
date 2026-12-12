// Render the offline review. All state lives in this page and resets on reload.
const $ = (selector) => document.querySelector(selector);
const main = $('#main'),
  popup = $('#popup');
const pages = {
  tasks: ['radio', '录制任务'],
  history: ['history', '录制历史'],
  logs: ['square-terminal', '运行日志'],
  accounts: ['key-round', '账号管理'],
  settings: ['settings', '偏好设置'],
};
let page = 'tasks',
  tab = 'all',
  level = '全部级别',
  logQuery = '',
  toastTimeout;
function esc(value) {
  return String(value)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}
function icon(name, n = 17) {
  return `<svg width="${n}" height="${n}" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round">${glyphs[name]}</svg>`;
}
function btn(action, label, symbol = '', type = '', attrs = '') {
  return `<button type="button" class="${type}" data-act="${action}" ${attrs}>${symbol ? icon(symbol) : ''}${label}</button>`;
}
function roundBtn(action, label, symbol, attrs = '') {
  return btn(action, '', symbol, 'icon-btn', `title="${label}" aria-label="${label}" ${attrs}`);
}
function select(id, list, val, label) {
  const options = list.map((v) => `<option ${v == val ? 'selected' : ''}>${esc(v)}</option>`).join('');
  return `<span class="select"><select aria-label="${label}" id="${id}">${options}</select>${icon('chevron-down', 15)}</span>`;
}
function toast(msg) {
  const bar = $('#toast');
  bar.textContent = msg;
  bar.classList.add('shown');
  clearTimeout(toastTimeout);
  toastTimeout = setTimeout(() => bar.classList.remove('shown'), 3200);
}
function sidebar() {
  const navItem = (key) =>
    btn(
      'go',
      pages[key][1],
      pages[key][0],
      key === page ? 'selected' : '',
      `data-page="${key}" ${key === page ? 'aria-current="page"' : ''}`,
    );
  $('#side').innerHTML = `
    <div class="brand"><img src="../icon/live-downloader.svg" width="36" height="36" alt=""><b>Live Downloader</b></div>
    <nav>
      <h3>工作区</h3>${navItem('tasks')}${navItem('history')}${navItem('logs')}
      <h3>管理</h3>${navItem('accounts')}${navItem('settings')}
    </nav>
    <div class="side-foot">
      <section class="disk">
        <div class="line">${icon('hard-drive', 17)}<b>本地磁盘 (${esc(currentDirectory()[0].toUpperCase())}:)</b></div>
        <div class="gauge"><i style="width:68.1%"></i></div>
        <small>剩余 326.4 GB <span>/ 1 TB</span></small>
      </section>
      ${btn('setup', '安装预览', 'package', 'preview-btn')}
      <footer>离线原型 · 模拟数据 ${roundBtn('reset', '重置预览', 'rotate-ccw')}</footer>
    </div>`;
}
function render() {
  const scrollTop = page === 'tasks' ? main.querySelector('.queue')?.scrollTop : 0;
  main.classList.toggle('task-page', page === 'tasks');
  sidebar();
  main.innerHTML = {
    tasks: renderTasks,
    history: renderHistory,
    logs: renderLogs,
    accounts: renderAccounts,
    settings: renderSettings,
  }[page]();
  refreshUpdateControls();
  if (scrollTop) main.querySelector('.queue').scrollTop = scrollTop;
}
const header = (buttons = '', subtitle = '') =>
  `<header><div><h1>${pages[page][1]}</h1>${subtitle ? `<p>${subtitle}</p>` : ''}</div><div class="line">${buttons}</div></header>`;
const empty = (msg, sub) => `<div class="empty">${icon('inbox', 40)}<h2>${msg}</h2><p>${sub}</p></div>`;
const art = (t, live = true) =>
  `<div class="art art${t.cover}">${live ? '<span><i></i>LIVE</span>' : ''}</div>`;
const site = (t) =>
  `<span class="site"><i class="${t.site === 'YouTube' ? 'yt' : 'bili'}"></i>${t.site}</span><i class="sep"></i>${t.station}`;
const speed = () =>
  running()
    .reduce((n, t) => n + t.speed, 0)
    .toFixed(2);
function spark(t) {
  const v =
    t.cover % 2
      ? [
          27, 25, 19, 23, 24, 22, 9, 18, 13, 15, 23, 24, 11, 20, 12, 7, 16, 18, 12, 13, 19, 9, 8, 14, 11, 20,
          17, 21, 15, 12, 7, 13, 11,
        ]
      : [
          24, 26, 15, 18, 13, 22, 20, 11, 17, 19, 9, 6, 13, 14, 20, 19, 11, 9, 18, 13, 21, 25, 14, 19, 9, 13,
          11, 16, 8, 5, 15, 11, 13,
        ];
  const line = v.map((y, i) => (i ? 'L' : 'M') + i * 4 + ' ' + y).join(' ');
  return `<svg class="spark" width="130" height="38" viewBox="0 0 130 38" aria-hidden="true">
    <defs><linearGradient id="fade${t.id}" x1="0" y1="0" x2="0" y2="1"><stop stop-color="currentColor" stop-opacity=".3"/><stop offset="1" stop-color="currentColor" stop-opacity="0"/></linearGradient></defs>
    <path d="${line}V37H0Z" fill="url(#fade${t.id})"/><path d="${line}" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/>
    </svg>`;
}
function status(t) {
  if (t.running) return '<span class="badge active"><i></i>录制中</span>';
  return t.unmatched
    ? '<span class="badge warn">无匹配 · 已保留</span>'
    : '<span class="badge">待录制</span>';
}
function taskCard(t) {
  const id = `data-id="${t.id}"`;
  const choice = (label) => btn('edit', label + icon('chevron-down', 13), '', 'chip', id);
  const length = t.limit ? duration(t.limit) : '录到结束';
  const source = t.fromStart ? '从头开始' : '从当前开始';
  const stats = `<div class="stats">
    <b>${icon('clock-3', 15)}<time id="time${t.id}">${duration(t.elapsed)}</time></b>
    <span>${icon('hard-drive', 15)}<span id="size${t.id}">${size(t)}</span></span>
    <span class="rate">${icon('arrow-down', 16)}${t.speed.toFixed(2)} MB/s</span></div>`;
  return `<article class="task" data-task="${t.id}">
    ${art(t)}
    <div class="task-copy">
      <div class="task-title"><h2 title="${t.title}">${t.title}</h2>${status(t)}</div>
      <div class="meta">${site(t)}${t.running ? `<i class="sep"></i>${t.quality}<i class="sep"></i>${t.container}` : ''}</div>
      ${t.running ? stats : `<div class="choices">${choice(t.quality)}${choice(source)}${choice(length)}</div>`}
    </div>
    ${t.running ? `<div class="trend">${spark(t)}<small>${t.limit ? '限时 ' + length : length}</small></div>` : ''}
    <div class="actions">
      ${t.running ? btn('stop', '停止', 'square', 'stop', id) : btn('start', '录制', 'play', 'start', id)}
      ${roundBtn(t.running ? 'detail' : 'edit', '录制选项', 'sliders-horizontal', id)}
    </div>
    ${t.running && t.limit ? `<div class="progress"><i id="progress${t.id}" style="width:${(100 * t.elapsed) / t.limit}%"></i></div>` : ''}
  </article>`;
}
function renderTasks() {
  const active = running(),
    idle = waiting();
  const tabs = [
    ['all', '全部', tasks],
    ['running', '录制中', active],
    ['idle', '待录制', idle],
  ];
  const list = tabs.find((row) => row[0] === tab)[2];
  return (
    header(
      btn('stop-all', '全部取消', 'circle-stop', 'danger', active.length ? '' : 'disabled') +
        btn('add', '添加直播', 'plus', 'primary'),
    ) +
    `<div class="toolbar">
      <div class="tabs">${tabs.map(([key, label, group]) => btn('tab', `${label}<span>${group.length}</span>`, '', tab === key ? 'chosen' : '', `data-key="${key}" aria-pressed="${tab === key}"`)).join('')}</div>
      <div class="line">
        ${btn('filter', '批量筛选', 'sliders-horizontal', 'text-btn', idle.length ? '' : 'disabled')}
        <span class="divide"></span>
        ${btn('start-all', '全部开始', 'play', 'text-btn mint', idle.length ? '' : 'disabled')}
      </div>
    </div>
    <div id="update-notice" role="status" hidden></div>
    <div class="stack queue">${list.map(taskCard).join('') || empty('暂无符合条件的任务', '添加直播链接或切换上方标签查看其他任务。')}</div>
    <div class="statusbar"><span>${icon('activity', 16)} 并发 ${active.length} / ${preferences.concurrent}</span>
      <span>${icon('arrow-down', 16)} ${speed()} MB/s</span>
      ${storageControls()}</div>`
  );
}
function renderHistory() {
  return (
    header('', '已确认停止或录制完成的任务会保存在这里。') +
    ['今天', '昨天']
      .map(
        (day) =>
          `<h3 class="day">${day}</h3><div class="stack history">${historyRows
            .filter((t) => t.day === day)
            .map(
              (t) => `
      <article class="task">${art(t, false)}
        <div class="task-copy"><h2>${t.title}</h2><div class="meta">${t.time}<i class="sep"></i>${duration(t.elapsed)}<i class="sep"></i>${t.quality}<i class="sep"></i>${t.container}<i class="sep"></i>${size(t)}</div></div>
        ${t.saved ? '<span class="badge active">已完成</span>' : '<span class="badge warn">未完成</span>'}
        ${btn('details', '文件详情', 'file-video', '', `data-id="${t.id}"`)}
      </article>`,
            )
            .join('')}</div>`,
      )
      .join('')
  );
}
function logRows() {
  return logs.filter(
    (row) =>
      (level === '全部级别' || row[1] === level) &&
      row.join(' ').toLowerCase().includes(logQuery.toLowerCase()),
  );
}
function logBody() {
  return (
    logRows()
      .map(
        ([time, lvl, task, message]) =>
          `<div class="entry"><time>${time}</time><strong class="${lvl}">${lvl}</strong><span>${task}</span><div>${esc(message)}</div></div>`,
      )
      .join('') || empty('没有匹配的日志', '请修改关键词或日志级别。')
  );
}
function renderLogs() {
  return (
    header(
      btn('export-raw', '导出原始日志', 'file-text') + btn('export', '导出日志', 'file-down', 'primary'),
      '普通日志按当前筛选导出。原始日志包含整个会话的工具输出。',
    ) +
    `<div class="line tools">${select('level', ['全部级别', 'INFO', 'CMD', 'OK', 'WARN'], level, '日志级别')}
    <label class="search">${icon('search')}<input id="search" placeholder="搜索任务或命令" value="${esc(logQuery)}"></label>
    <span class="privacy">${icon('shield-check', 16)} 已脱敏</span></div>
    <section class="console"><div class="console-top">${icon('square-terminal', 17)} Live Downloader <span> / </span> session.log</div><div id="log-lines">${logBody()}</div></section>`
  );
}
function renderAccounts() {
  return (
    header(btn('import', '导入账号', 'plus', 'primary'), '为需要登录的直播选择本人已获授权的账号。') +
    `<div class="hint">${icon('shield-check', 24)}<div><b>账号信息仅保存在本机</b><p>默认仅本次使用。选择记住后，由当前 Windows 用户加密保存。日志与导出文件隐藏身份信息。</p></div></div>
    <h3 class="day">站点账号 · ${accounts.length}</h3><div class="stack">${
      accounts
        .map(
          (a, i) => `
      <article class="account"><div class="avatar">${icon('user-round', 23)}</div><div><h2>${a.nickname}</h2><div class="meta"><i class="${a.site === 'YouTube' ? 'yt' : 'bili'}"></i>${a.site} <i class="sep"></i>${a.temporary ? '仅本次使用' : '本机加密保存'}</div></div>
        <span class="badge ${a.valid ? 'active' : 'warn'}">${a.valid ? '可用' : '已过期'}</span>
        ${btn('import', '重新导入', 'refresh-cw', '', `data-index="${i}"`)}${roundBtn('remove', '移除账号', 'trash-2', `data-index="${i}"`)}
      </article>`,
        )
        .join('') || empty('暂无账号', '无需登录的公开直播可直接解析。')
    }</div>
    <p class="notice">${icon('info', 16)} 此处均为示例账号。离线原型不会读取真实凭据。</p>`
  );
}
function renderSettings() {
  const p = preferences;
  const row = (name, desc, control) =>
    `<div class="pref"><div><b>${name}</b><p>${desc}</p></div>${control}</div>`;
  const toggle = (key, label) =>
    `<input class="switch" type="checkbox" aria-label="${label}" id="${key}" ${p[key] ? 'checked' : ''}>`;
  return (
    header(btn('save', '保存设置', 'check', 'primary'), '仅在本次预览中生效，重新打开后重置。') +
    `<section id="component" class="group" aria-label="yt-dlp 更新"></section>
    <h3 class="day">录制与存储</h3><section class="group">
    ${row('默认保存位置', temporaryDirectory ? '临时目录正在使用中。恢复默认后，新录制将使用此位置。' : '更改后仅影响随后开始的录制。', directoryInput('directory', p.directory, '默认保存位置'))}
    ${row('默认分辨率', '直播源无此画质时默认选取最高可用项。', select('quality', ['最高可用', '2160p', '1440p', '1080p', '720p', '480p'], p.quality, '默认分辨率'))}
    ${row('封装格式', '优先使用 MKV，减少异常中断造成的损失。', select('format', ['MKV', 'MP4'], p.format, '封装格式'))}
    ${row('并发上限', '达到上限后，其他直播将保留在待录制列表。', select('concurrent', [1, 2, 3, 4, 5, 6], p.concurrent, '并发上限'))}
  </section><h3 class="day">任务行为</h3><section class="group">
    ${row('断线自动重试', '网络中断时最多尝试重连 3 次。', toggle('retry', '断线自动重试'))}
    ${row('录制前确认目录', '每次开始录制时确认本次的文件保存位置。', toggle('confirmFolder', '录制前确认目录'))}
  </section>`
  );
}
