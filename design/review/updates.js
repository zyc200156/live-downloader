// A deterministic, offline illustration. No network requests or executable replacement.
const updater = {
  current: '2026.11.23',
  offered: '2026.12.06',
  phase: 'idle',
  percent: 0,
};
const isUpdating = () => updater.phase === 'installing';
const updateStage = () =>
  updater.percent < 65 ? '正在下载' : updater.percent < 90 ? '校验签名与文件' : '正在切换版本';

function setUpdatePhase(phase, message) {
  updater.phase = phase;
  if (message) recordLog(null, 'yt-dlp · ' + message);
  refreshUpdateControls();
  if (page === 'logs' && message) $('#log-lines').innerHTML = logBody();
  if (popup.open && popup.querySelector('.update-panel')) showUpdatePanel();
}
function refreshUpdateControls() {
  const section = $('#component');
  const notice = $('#update-notice');
  const { phase, current, offered } = updater;
  const queued = phase === 'queued';
  if (section) {
    const state = {
      idle: '手动检查',
      checking: '正在检查…',
      available: '可更新至 ' + offered,
      queued: '等待录制结束',
      installing: '更新中',
      done: '已更新',
      latest: '已是最新版本',
    }[phase];
    const action = {
      idle: '检查更新',
      checking: '检查中…',
      available: '查看更新',
      queued: '取消等待',
      installing: '查看进度',
      done: '检查更新',
      latest: '检查更新',
    }[phase];
    section.innerHTML = `<div class="component-copy">
      <div class="component-icon">${icon('square-terminal', 23)}</div>
      <div><div class="line"><b>yt-dlp 更新</b><span class="badge">稳定版</span></div>
      <p aria-live="polite">当前版本 ${current}　·　<span class="${phase === 'idle' ? '' : 'mint'}">${state}</span></p></div></div>
      ${btn(queued ? 'update-cancel' : 'update-check', action, queued ? 'x' : 'refresh-cw', queued ? '' : 'start', phase === 'checking' ? 'disabled' : '')}`;
  }
  if (notice) {
    notice.hidden = !queued && !isUpdating();
    if (queued) {
      notice.innerHTML = `${icon('clock-3')}<span>yt-dlp 将在全部录制结束后更新</span>${btn('update-cancel', '取消等待', '', 'text-btn')}`;
    } else if (isUpdating()) {
      notice.innerHTML = `${icon('refresh-cw')}<span>yt-dlp 正在更新 · <span data-update-progress>${updater.percent}%</span></span>${btn('update-check', '查看进度', '', 'text-btn')}`;
    } else notice.replaceChildren();
    for (const el of main.querySelectorAll('[data-act=add],[data-act=start],[data-act=start-all]')) {
      el.disabled = isUpdating() || (el.dataset.act === 'start-all' && !waiting().length);
    }
  }
}

function showUpdatePanel() {
  const busy = running().length > 0;
  const { phase, current, offered, percent } = updater;
  const available = phase === 'available';
  const checking = phase === 'checking';
  const title = checking
    ? '正在检查更新'
    : available
      ? '发现新版本'
      : isUpdating()
        ? '正在更新 yt-dlp'
        : phase === 'done'
          ? '更新完成'
          : '已是最新版本';
  const symbol = checking
    ? 'refresh-cw'
    : available
      ? 'arrow-down-to-line'
      : isUpdating()
        ? 'package'
        : 'circle-check';
  const versions = `<div class="version-row"><span>当前版本</span><b>${current}</b></div>
    ${available || isUpdating() ? `<div class="version-row"><span>新版本</span><b class="mint">${offered}</b></div>` : ''}`;
  let extra = '';
  let actions = btn('close', '完成', '', 'primary');
  if (available) {
    extra = `<div class="update-policy">
      ${icon(busy ? 'clock-3' : 'shield-check', 19)}
      <p>${
        busy
          ? `正在录制 ${running().length} 路。最后一路结束后更新，可随时取消等待。`
          : '当前没有正在录制的任务。更新期间将暂时停用解析与新录制。'
      }</p></div>`;
    actions =
      btn('close', '稍后再说') +
      btn(
        'update-apply',
        busy ? '空闲时更新' : '立即更新',
        busy ? 'clock-3' : 'arrow-down-to-line',
        'primary',
      );
  } else if (checking) {
    extra = '<progress class="update-progress" aria-label="检查更新"></progress>';
    actions = btn('close', '后台检查');
  } else if (isUpdating()) {
    extra = `<div class="update-transfer"><div><span id="update-stage">${updateStage()}</span>
      <span data-update-progress>${percent}%</span></div>
      <progress class="update-progress" value="${percent}" max="100" aria-label="更新进度"></progress></div>`;
    actions = btn('close', '在后台继续');
  }
  popup.innerHTML = `<div class="dialog-top"><h2 id="modal-title">yt-dlp 更新</h2>${roundBtn('close', '关闭', 'x')}</div>
    <div class="dialog-body update-panel">
      <div class="component-copy"><div class="component-icon">${icon(symbol, 24)}</div>
        <div><h2 aria-live="polite">${title}</h2><p>官方稳定版 · Windows x64</p></div>
      </div>
      <div class="version-list">${versions}</div>${extra}
      ${note('离线演示使用示例版本，不会联网或修改本机的 yt-dlp。')}
    </div><div class="dialog-bottom">${actions}</div>`;
  if (!popup.open) popup.showModal();
  popup.querySelector('.dialog-bottom button').focus();
}

function checkComponent() {
  if (updater.phase === 'available' || isUpdating()) return showUpdatePanel();
  if (updater.phase === 'checking' || updater.phase === 'queued') return;
  setUpdatePhase('checking');
  showUpdatePanel();
  setTimeout(() => {
    const latest = updater.current === updater.offered;
    setUpdatePhase(
      latest ? 'latest' : 'available',
      latest ? '已是最新版本' : '发现稳定版 ' + updater.offered,
    );
    if (!popup.open) toast(latest ? 'yt-dlp 已是最新版本' : 'yt-dlp 可用更新 ' + updater.offered);
  }, 700);
}
function installComponent() {
  if (running().length || !['queued', 'available'].includes(updater.phase)) return;
  updater.percent = 0;
  setUpdatePhase('installing', '开始模拟更新至 ' + updater.offered);
  const timer = setInterval(() => {
    updater.percent += 5;
    document
      .querySelectorAll('[data-update-progress]')
      .forEach((el) => (el.textContent = updater.percent + '%'));
    if ($('#update-stage')) {
      $('#update-stage').textContent = updateStage();
      $('.update-progress').value = updater.percent;
    }
    if (updater.percent >= 100) {
      clearInterval(timer);
      updater.current = updater.offered;
      setUpdatePhase('done', '模拟更新完成 ' + updater.current);
      if (!popup.open) toast('yt-dlp 已更新至 ' + updater.current + '（模拟）');
    }
  }, 200);
}
function resumeUpdateWhenIdle() {
  if (updater.phase === 'queued' && !running().length) installComponent();
}
function updateAction(action) {
  if (action === 'update-check') checkComponent();
  if (action === 'update-apply' && updater.phase === 'available') {
    if (!running().length) return installComponent();
    popup.close();
    setUpdatePhase('queued', '已安排空闲时更新');
    toast('已安排更新，正在录制的任务不受影响');
  }
  if (action === 'update-cancel' && updater.phase === 'queued') {
    setUpdatePhase('available', '已取消等待');
    toast('已取消等待，继续使用 ' + updater.current);
  }
}
