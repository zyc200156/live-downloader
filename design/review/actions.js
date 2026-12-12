function startSelection(list) {
  function run() {
    const n = list.filter(start).length;
    if (n) tab = 'all';
    return n === list.length
      ? '开始模拟录制 ' + n + ' 路直播'
      : '并发数已达上限，' + (list.length - n) + ' 路保留在待录制列表';
  }
  if (preferences.confirmFolder) {
    dialog(
      '确认保存位置',
      `<p>本次选择了 ${list.length} 路直播，将保存到${temporaryDirectory ? '临时' : '默认'}目录。</p><div class="filepath">${esc(currentDirectory())}</div>`,
      '开始录制',
      run,
    );
  } else {
    toast(run());
    render();
  }
}
function savePrefs() {
  const directory = cleanDirectory($('#directory').value);
  if (!directory) return toast('请填写含盘符的有效 Windows 本地目录');
  const concurrent = +$('#concurrent').value;
  if (concurrent < running().length) return toast('并发上限不能小于当前录制路数');
  if (temporaryDirectory && sameDirectory(temporaryDirectory, directory)) temporaryDirectory = '';
  Object.assign(preferences, {
    directory,
    concurrent,
    quality: $('#quality').value,
    format: $('#format').value,
    retry: $('#retry').checked,
    confirmFolder: $('#confirmFolder').checked,
  });
  render();
  toast('设置已保存到本次预览');
}
function navigate(target) {
  page = target;
  render();
  main.scrollTop = 0;
}
document.addEventListener('click', (event) => {
  const hit = event.target.closest('button[data-act]');
  if (!hit || hit.disabled) return;
  const { act, id, key, index } = hit.dataset;
  if (act.startsWith('update-')) return updateAction(act);
  if (isUpdating() && ['add', 'start', 'start-all'].includes(act))
    return toast('yt-dlp 正在更新，完成后即可开始新任务');
  const task = tasks.find((t) => t.id === +id);
  switch (act) {
    case 'go':
      navigate(hit.dataset.page);
      break;
    case 'tab':
      tab = key;
      $('.queue').scrollTop = 0;
      render();
      break;
    case 'reset':
      if (desktop) desktop.postMessage({ action: 'reset' });
      else location.reload();
      break;
    case 'setup':
      showSetup();
      break;
    case 'close':
      popup.close();
      break;
    case 'edit':
      openOptions(task);
      break;
    case 'detail':
      openDetail(task);
      break;
    case 'details':
      openHistory(historyRows.find((t) => t.id === +id));
      break;
    case 'filter':
      openFilter();
      break;
    case 'start':
      startSelection([task]);
      break;
    case 'start-all':
      startSelection(waiting());
      break;
    case 'stop':
      openStop(task);
      break;
    case 'stop-all':
      openStop();
      break;
    case 'add':
      openAdd();
      break;
    case 'export':
      exportLog();
      break;
    case 'export-raw':
      confirmRawLog();
      break;
    case 'save':
      savePrefs();
      break;
    case 'destination':
      openDestination();
      break;
    case 'temporary':
      editTemporary();
      break;
    case 'restore-directory':
      temporaryDirectory = '';
      render();
      toast('之后开始的录制将使用默认目录');
      break;
    case 'browse':
      browseDirectory(hit.dataset.field);
      break;
    case 'import':
      openImport(index);
      break;
    case 'remove':
      dialog(
        '移除账号？',
        `<p>将移除 ${accounts[index].nickname} 的本地授权。需要登录的直播下次解析时须重新导入账号。</p>`,
        '确认移除',
        () => {
          accounts.splice(index, 1);
          return '已移除示例账号';
        },
        true,
      );
      break;
  }
});
main.addEventListener('input', (event) => {
  if (event.target.id === 'search') logQuery = event.target.value;
  else if (event.target.id === 'level') level = event.target.value;
  else return;
  $('#log-lines').innerHTML = logBody();
});
popup.addEventListener('close', () => {
  // A new dialog might have opened before the previous close event was delivered.
  if (!popup.open) popup.replaceChildren();
});

function advanceClock() {
  // Pause the simulation during dialogs so the confirmation list stays exact.
  if (document.hidden || document.querySelector('dialog[open]')) return;
  let completed = 0;
  for (const t of running()) {
    t.elapsed++;
    if (t.limit && t.elapsed >= t.limit) {
      finish(t, '已达指定时长');
      completed++;
      continue;
    }
    if (!$('#time' + t.id)) continue;
    $('#time' + t.id).textContent = duration(t.elapsed);
    $('#size' + t.id).textContent = size(t);
    if (t.limit) $('#progress' + t.id).style.width = (100 * t.elapsed) / t.limit + '%';
  }
  if (completed) {
    if (page === 'tasks' || page === 'history') render();
    if (page === 'logs') $('#log-lines').innerHTML = logBody();
    toast(completed + ' 路已达指定时长，可在录制历史查看');
  }
}
render();
setInterval(advanceClock, 1000);
