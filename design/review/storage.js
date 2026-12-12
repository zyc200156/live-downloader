// Only the Windows build can request Explorer or a system folder dialog.
// The static browser preview renders a folder from the in-memory fixtures.
function cleanDirectory(value) {
  const path = value.trim().replace(/\//g, '\\');
  if (!/^[A-Za-z]:\\/.test(path) || path.length > 240) return '';
  const parts = path.slice(3).split('\\').filter(Boolean);
  const invalidPart = (part) =>
    /[<>:"|?*\x00-\x1f]|[ .]$/.test(part) || /^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)/i.test(part);
  if (parts.some(invalidPart)) return '';
  return path[0].toUpperCase() + ':\\' + parts.join('\\');
}
const sameDirectory = (a, b) => a.toLowerCase() === b.toLowerCase();

function storageControls() {
  const label = temporaryDirectory ? '临时' : '默认';
  const path = esc(currentDirectory());
  return `<div class="destinations">
    ${btn(
      'destination',
      `<span class="path-text" title="${path}">${path}</span>`,
      'folder-open',
      'open-folder',
      `aria-label="打开${label}保存目录，${path}" title="打开${label}保存目录"`,
    )}
    ${temporaryDirectory ? '<span class="badge active">临时</span>' : ''}
    ${btn('temporary', temporaryDirectory ? '更改临时目录' : '设置临时目录', 'folder-input', 'change-folder')}
    ${temporaryDirectory ? btn('restore-directory', '恢复默认', 'rotate-ccw', 'restore') : ''}
  </div>`;
}
function directoryInput(id, path, label) {
  return `<div class="directory-input">
    <label class="path">${icon('folder')}<input id="${id}" aria-label="${label}" maxlength="240" value="${esc(path)}" ${desktop ? 'readonly' : ''}></label>
    ${desktop ? btn('browse', '浏览…', '', '', `data-field="${id}"`) : ''}
  </div>`;
}

function editTemporary() {
  const examples = ['D:\\Videos\\本场录制', 'E:\\直播存档'];
  const hint = desktop
    ? '点「浏览…」选择本机文件夹。'
    : '可输入 Windows 路径或选用示例。浏览器预览不会读写目录。';
  const quick = desktop
    ? ''
    : `<div class="choices folder-examples">${examples.map((path) => btn('sample-directory', path, 'folder', 'chip')).join('')}</div>`;
  dialog(
    temporaryDirectory ? '更改临时目录' : '设置临时目录',
    `<div class="default-preview"><small>默认保存目录</small><div>${esc(preferences.directory)}</div></div>
    ${field('临时保存目录', directoryInput('temporary-directory', currentDirectory(), '临时保存目录') + quick + `<small>${hint}</small>`)}
    ${note('只影响之后开始的录制。已开始的任务继续使用原目录，默认设置不变。恢复默认或退出本次预览后失效。')}`,
    '本次使用',
    () => {
      const value = cleanDirectory($('#temporary-directory').value);
      if (!value) return invalid('请输入有效的本地目录，例如 D:\\Videos\\直播。');
      if (sameDirectory(value, preferences.directory))
        return invalid('所选位置与默认目录相同，请选用其他目录。');
      temporaryDirectory = value;
      return '已切换临时目录，不影响正在录制的任务';
    },
  );
  const input = $('#temporary-directory');
  if (!desktop) {
    popup.querySelectorAll('[data-act=sample-directory]').forEach((button) => {
      button.onclick = () => {
        input.value = button.textContent;
        $('#error').textContent = '';
      };
    });
    input.select();
  } else {
    popup.querySelector('[data-act=browse]').focus();
  }
}

function openDestination() {
  const folder = currentDirectory();
  if (desktop) {
    desktop.postMessage({ action: 'open', path: folder });
    return;
  }
  const contents = [...running(), ...historyRows].filter((t) => sameDirectory(t.folder, folder));
  const items = contents
    .map((t) => {
      const name = t.title + '_' + pad(t.id) + (t.saved ? '' : '.part') + '.' + t.container.toLowerCase();
      return `<div class="file-entry">${icon('file-video', 18)}<span title="${esc(name)}">${esc(name)}</span><small>${size(t)}</small></div>`;
    })
    .join('');
  dialog(
    '文件夹预览',
    `
    <div class="folder-bar">${icon('folder-open', 21)}<div><small>${temporaryDirectory ? '临时' : '默认'}保存目录</small><div>${esc(folder)}</div></div></div>
    <div class="file-list">${items || '<div class="no-files">此目录暂无录制文件</div>'}</div>
    ${note('浏览器仅显示模拟文件。使用 Windows 预览版，点击同一图标即可打开本机的文件资源管理器。')}`,
    '关闭',
  );
}

function browseDirectory(id) {
  if (!desktop || !['directory', 'temporary-directory'].includes(id)) return;
  desktop.postMessage({ action: 'pick', field: id, path: $('#' + id).value });
}

if (desktop) {
  desktop.addEventListener('message', ({ data }) => {
    if (data.action === 'picked' && ['directory', 'temporary-directory'].includes(data.field)) {
      const input = document.getElementById(data.field);
      if (input && cleanDirectory(data.path)) {
        input.value = data.path;
        if ($('#error')) $('#error').textContent = '';
      }
    } else if (data.action === 'error' && popup.open) {
      invalid(data.message);
    } else if (data.message) toast(data.message);
  });
}
