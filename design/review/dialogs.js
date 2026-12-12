// One native dialog at a time. Cancel, Esc and the close button never apply changes.
function dialog(title, content, actionLabel, onConfirm, destructive = false) {
  popup.innerHTML = `<div class="dialog-top"><h2 id="modal-title">${title}</h2>${roundBtn('close', '关闭', 'x')}</div>
    <div class="dialog-body">${content}<p id="error" role="alert"></p></div>
    <div class="dialog-bottom">${onConfirm ? btn('close', '返回', '', 'back') : ''}${btn('confirm', actionLabel, '', destructive ? 'destructive' : 'primary')}</div>`;
  popup.showModal();
  popup.querySelector('[data-act=confirm]').onclick = () => {
    const message = onConfirm?.();
    if (message === false) return;
    popup.close();
    render();
    if (message) toast(message);
  };
  if (destructive) popup.querySelector('.back').focus();
}
function invalid(message) {
  $('#error').textContent = message;
  return false;
}
const field = (label, control) => `<div class="field"><b>${label}</b>${control}</div>`;
const mini = (t) =>
  `<div class="mini">${art(t, false)}<div><b>${t.title}</b><div class="meta">${site(t)}</div></div></div>`;
const note = (text, style = '') => `<p class="note ${style}">${icon('info', 16)}${text}</p>`;

function openAdd() {
  const samples = 'https://live.example.com/stage\nhttps://live.example.com/lake';
  const valid = accounts.filter((a) => a.valid);
  const options = ['仅公开内容', ...valid.map((a) => a.site + ' · ' + a.nickname)];
  dialog(
    '添加直播',
    `
    <div class="field"><label for="urls">直播链接<span>每行一个，最多 20 条</span></label>
      <textarea id="urls" rows="4" spellcheck="false" maxlength="5000" placeholder="粘贴直播链接">${samples}</textarea></div>
    ${field('解析账号', select('account', options, options[0], '解析账号'))}
    ${note('离线预览仅按链接数量生成示例卡片，不会访问网址。请勿输入含登录信息的链接。')}`,
    '解析并添加',
    () => {
      const rows = $('#urls')
        .value.split(/\r?\n/)
        .map((x) => x.trim());
      const lines = rows.filter(Boolean);
      const input = [...new Set(lines)];
      if (!input.length || lines.length > 20) return invalid('请填写 1 至 20 行直播链接。');
      for (const line of input) {
        try {
          const url = new URL(line);
          if (!['https:', 'http:'].includes(url.protocol) || url.username || url.password) throw Error();
        } catch {
          return invalid('请检查第 ' + (rows.indexOf(line) + 1) + ' 行，填写完整的 HTTP 或 HTTPS 链接。');
        }
      }
      const fresh = input.map((_, i) =>
        createTask(i % catalog.length, {
          title: catalog[i % catalog.length].title + ' · 示例 ' + (nextId + 1),
        }),
      );
      tasks.unshift(...fresh);
      recordLog(null, '模拟解析完成，已添加 ' + fresh.length + ' 路直播', [
        '[cmd] yt-dlp --dump-single-json --skip-download [链接已隐藏]',
        '[yt-dlp:stdout] ' + JSON.stringify({ live_status: 'is_live', count: fresh.length }),
      ]);
      tab = 'idle';
      main.scrollTop = 0;
      $('.queue').scrollTop = 0;
      $('#urls').value = '';
      return (
        '已添加 ' + fresh.length + ' 路示例直播' + (input.length < lines.length ? '，已忽略本次重复项' : '')
      );
    },
  );
}
function openOptions(t) {
  const radio = (name, val, label, checked, disabled = false) => `<label class="option">
    <input type="radio" name="${name}" value="${val}" ${checked ? 'checked' : ''} ${disabled ? 'disabled' : ''}>${label}</label>`;
  dialog(
    '录制选项',
    `${mini(t)}
    ${field('分辨率与帧率', select('preset', t.formats, t.quality, '分辨率与帧率'))}
    ${field(
      '录制起点',
      `<div class="line">${radio('from', 'live', '从当前开始', !t.fromStart)}${radio('from', 'begin', '从头开始', t.fromStart, !t.rewind)}</div>
    ${t.rewind ? '' : '<small>此直播源没有提供可回看的开播片段。</small>'}`,
    )}
    ${field(
      '录制时长',
      `<div class="line">${radio('length', 'end', '录到结束', !t.limit)}${radio('length', 'custom', '指定时长', !!t.limit)}</div>
      <div id="clock" class="line"><input aria-label="小时" type="number" id="hours" min="0" max="99" value="${Math.floor((t.limit || 3600) / 3600)}">时
      <input aria-label="分钟" type="number" id="minutes" min="0" max="59" value="${Math.floor(t.limit / 60) % 60}">分
      <input aria-label="秒" type="number" id="seconds" min="0" max="59" value="${t.limit % 60}">秒</div>`,
    )}
    ${note('指定时长按录入的视频长度计算，直播提前结束时自动停止。')}`,
    '保存选项',
    () => {
      const fixed = $('[name=length]:checked').value === 'custom';
      const inputs = [...$('#clock').querySelectorAll('input')];
      const [h, m, s] = inputs.map((x) => x.valueAsNumber);
      const seconds = h * 3600 + m * 60 + s;
      if (fixed && (!seconds || inputs.some((x) => !x.validity.valid)))
        return invalid('请填写有效时长，范围为 00:00:01 至 99:59:59。');
      t.quality = $('#preset').value;
      t.unmatched = false;
      t.fromStart = $('[name=from]:checked').value === 'begin';
      t.limit = fixed ? seconds : 0;
      return '已保存本路录制选项';
    },
  );
  const refresh = () => {
    const off = $('[name=length]:checked').value === 'end';
    $('#clock').classList.toggle('faded', off);
    $('#clock')
      .querySelectorAll('input')
      .forEach((x) => (x.disabled = off));
  };
  popup.querySelectorAll('[name=length]').forEach((el) => (el.onchange = refresh));
  refresh();
}
function openFilter() {
  const sources = waiting();
  dialog(
    '批量筛选',
    `<p>将以下条件应用到全部 ${sources.length} 路待录制直播。正在录制的任务保持原设置。</p>
    <div class="two">
      ${field('分辨率', select('res', ['不限', '2160p', '1440p', '1080p', '720p', '480p'], '1080p', '分辨率'))}
      ${field('帧率', select('fps', ['不限', '60 fps', '30 fps'], '60 fps', '帧率'))}
    </div><div id="matches"></div>${note('优先选择符合条件的最高画质。无匹配时保留该路原选项。')}`,
    '应用筛选',
    () => {
      const n = applyFilter(...values());
      tab = 'idle';
      return '已更新 ' + n + ' 路，保留 ' + (sources.length - n) + ' 路';
    },
  );
  const values = () => ['#res', '#fps'].map((id) => parseInt($(id).value) || 0);
  const refresh = () => {
    const [r, f] = values();
    $('#matches').innerHTML = sources
      .map((t) => {
        const match = findFormat(t, r, f);
        return `<div class="match"><span>${t.title}</span><small class="${match ? 'mint' : 'warn-text'}">${match || '无匹配 · 保留原选项'}</small></div>`;
      })
      .join('');
  };
  $('#res').onchange = refresh;
  $('#fps').onchange = refresh;
  refresh();
}
function openStop(t) {
  const targets = t ? [t] : running();
  const list = targets
    .map((v) => `<div class="match"><span>${v.title}</span><time>${duration(v.elapsed)}</time></div>`)
    .join('');
  dialog(
    t ? '停止这一路录制？' : '取消全部 ' + targets.length + ' 路录制？',
    `
    <div class="alert"><div class="mark">${icon('circle-stop', 24)}</div>
      <div><b>${t ? '其他直播将继续录制' : '所有正在录制的直播都将停止'}</b>
      <p>已录制的片段会保留在录制历史中。待录制任务不受影响。</p></div></div>
    <div class="affected">${list}</div>`,
    t ? '确认停止' : '确认全部取消',
    () => {
      targets.forEach((item) => finish(item, '手动停止'));
      tab = 'all';
      return '录制已停止，可在录制历史查看示例片段';
    },
    true,
  );
  popup.querySelector('.back').textContent = '继续录制';
}
function openDetail(t) {
  dialog(
    '录制详情',
    mini(t) +
      `<p>${t.quality}　·　${t.container}　·　${t.fromStart ? '从头开始' : '从当前开始'}　·　${t.limit ? '限时 ' + duration(t.limit) : '录到结束'}</p>` +
      field('本路保存目录', `<div class="filepath">${esc(t.folder)}</div>`) +
      note('录制中不能更改参数。切换临时目录不会移动本路文件。'),
    '知道了',
  );
}
function openHistory(t) {
  const folder = t.folder.replace(/\\+$/, '');
  dialog(
    '文件详情',
    mini(t) +
      `<p>${duration(t.elapsed)}　·　${t.quality}　·　${size(t)}</p>
    <div class="filepath">${esc(folder)}\\${t.title}_${pad(t.id)}${t.saved ? '' : '.part'}.${t.container.toLowerCase()}</div>` +
      note(t.saved ? '这是示例路径，离线原型不会创建视频文件。' : '模拟网络中断，临时片段已保留。'),
    '关闭',
  );
}
function openImport(index) {
  const account = accounts[index];
  const sites = account ? [account.site] : ['哔哩哔哩', 'YouTube'];
  dialog(
    account ? '重新导入账号' : '导入账号',
    `
    ${field('直播平台', select('platform', sites, sites[0], '直播平台'))}
    ${field('登录信息', `<div class="sample">${icon('file-text', 23)}<div><b>示例授权文件</b><p>仅演示导入流程，无需提供真实文件。</p></div></div>`)}
    <label class="check"><input type="checkbox" id="remember">在本机记住这个账号</label>
    ${note('默认仅本次使用。记住账号时将使用 Windows 当前用户加密，其他用户无法直接复用。')}`,
    '导入示例账号',
    () => {
      const target = {
        site: $('#platform').value,
        nickname: account?.nickname || 'Live •••• ' + pad(++lastDemoAccount),
        temporary: !$('#remember').checked,
        valid: true,
      };
      if (account) accounts[index] = target;
      else accounts.push(target);
      recordLog(null, '已导入示例账号');
      return '已导入示例账号';
    },
  );
}
