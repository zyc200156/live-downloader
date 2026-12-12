// Offline design preview only. No filesystem access or installation takes place.
function showSetup() {
  if (document.querySelector("dialog.setup-window[open]")) return;

  const dialog = document.createElement("dialog");
  dialog.className = "setup-window";
  dialog.lang = "zh-CN";
  dialog.setAttribute("aria-labelledby", "setup-title");
  const icon = '<img src="../icon/live-downloader.svg" alt="" draggable="false">';
  const locations = [
    "C:\\Program Files\\Live Downloader",
    "D:\\Apps\\Live Downloader",
    "E:\\Tools\\Live Downloader"
  ];
  const folder = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 8V6a2 2 0 0 1 2-2h5l3 3h6a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8Zm0 2h18"/></svg>';

  // Each trace bends at a different point to draw a woven signal across the panel.
  const traces = Array.from({ length: 28 }, (_, i) => {
    const t = i / 27;
    return `<path d="M-8 ${65 + t * 90} C55 ${60 + t * 140} 60 ${235 - t * 166} 129 ${116 - t * 24} S213 ${24 + 195 * t} 269 ${81 - 56 * t}" opacity="${0.9 - t * 0.73}"/>`;
  }).join("");

  dialog.innerHTML = `
    <div class="setup-top">
      ${icon}<span id="setup-title">Live Downloader 安装程序</span>
      <span class="setup-preview">模拟安装</span>
      <button type="button" class="setup-close" aria-label="关闭安装预览">
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="m6 6 12 12M18 6 6 18"/></svg>
      </button>
    </div>
    <div class="setup-layout">
      <div class="setup-brand" aria-hidden="true">
        ${icon}
        <div class="setup-name">Live<br>Downloader</div>
        <div class="setup-edition">Windows 桌面版</div>
        <svg class="setup-wave" viewBox="0 0 260 210" preserveAspectRatio="none">
          <defs>
            <linearGradient id="setup-signal" x1="0" x2="1" y1="0.4" y2="0.6">
              <stop stop-color="#38cca7"/><stop offset=".52" stop-color="#a8ffdb"/>
              <stop offset="1" stop-color="#48dbe7"/>
            </linearGradient>
          </defs>
          <g stroke="url(#setup-signal)" stroke-width="1.1" fill="none">${traces}</g>
        </svg>
      </div>
      <form class="setup-page">
        <div class="setup-content">
          <h2>准备安装</h2>
          <p>可使用默认安装位置，也可以选择其他文件夹。</p>
          <label for="setup-path">安装位置</label>
          <div class="setup-path-row">
            <div class="setup-field">
              ${folder}
              <input id="setup-path" type="text" required spellcheck="false" autocomplete="off">
            </div>
            <button type="button" class="setup-browse" aria-expanded="false" aria-controls="setup-locations">浏览…</button>
            <div id="setup-locations" role="group" aria-label="示例文件夹" hidden>
              <div>选择示例文件夹</div>
              ${locations.map(path => `<button type="button">${folder}${path}</button>`).join("")}
            </div>
          </div>
          <label class="setup-shortcut"><input type="checkbox" checked>创建桌面快捷方式</label>
        </div>
        <div class="setup-actions">
          <button type="button" class="setup-cancel">取消</button>
          <button type="submit" class="setup-primary" autofocus>开始安装</button>
        </div>
      </form>
    </div>`;

  const find = selector => dialog.querySelector(selector);
  const page = find(".setup-page");
  const path = find("#setup-path");
  const browse = find(".setup-browse");
  const choices = find("#setup-locations");
  const close = () => dialog.close();
  let timer;
  find(".setup-close").onclick = close;
  find(".setup-cancel").onclick = close;
  dialog.addEventListener("close", () => {
    clearInterval(timer);
    dialog.remove();
  }, { once: true });

  path.value = locations[0];
  path.oninput = () => path.setCustomValidity("");
  function toggleChoices(open) {
    choices.hidden = !open;
    browse.setAttribute("aria-expanded", String(open));
    if (open) choices.querySelector("button").focus();
  }
  browse.onclick = () => toggleChoices(choices.hidden);
  for (const [index, choice] of choices.querySelectorAll("button").entries()) {
    choice.onclick = () => {
      path.value = locations[index];
      path.setCustomValidity("");
      toggleChoices(false);
      browse.focus();
    };
  }
  const dismissChoices = event => {
    if (!choices.hidden && !choices.contains(event.target) && !browse.contains(event.target)) {
      toggleChoices(false);
    }
  };
  dialog.addEventListener("focusin", dismissChoices);
  dialog.addEventListener("pointerdown", dismissChoices);

  page.onsubmit = event => {
    event.preventDefault();
    const destination = path.value.trim();
    if (!/^[a-z]:\\[^<>:"|?*]+$/i.test(destination)) {
      path.setCustomValidity("请输入完整的 Windows 文件夹路径，例如 D:\\Apps\\Live Downloader。");
      path.reportValidity();
      return;
    }
    page.onsubmit = null;
    const shortcut = find(".setup-shortcut input").checked;
    page.innerHTML = `
      <div class="setup-content">
        <h2>正在安装</h2>
        <p class="setup-target"></p>
        <div class="setup-readout"><span role="status"></span><span></span></div>
        <progress max="100" value="0" aria-label="模拟安装进度"></progress>
      </div>
      <div class="setup-actions"><button type="button">取消</button></div>`;
    find(".setup-target").textContent = destination;
    const status = find(".setup-readout [role=status]");
    const progress = find("progress");
    const cancel = find(".setup-actions button");
    cancel.onclick = close;
    cancel.focus();
    const start = performance.now();
    function updateProgress() {
      const percent = Math.min(100, Math.floor((performance.now() - start) / 32));
      const message = percent < 15 ? "正在准备文件" :
        percent < 72 ? "正在复制应用文件" :
        shortcut && percent < 90 ? "正在创建桌面快捷方式" : "正在完成安装";
      if (status.textContent !== message) status.textContent = message;
      status.nextElementSibling.textContent = percent + "%";
      progress.value = percent;
      if (percent === 100) {
        clearInterval(timer);
        page.innerHTML = `
          <div class="setup-content">
            <svg class="setup-check" viewBox="0 0 48 48" aria-hidden="true">
              <circle cx="24" cy="24" r="23"/>
              <path d="m14 24 7 7 13-14" fill="none"/>
            </svg>
            <h2 role="status">安装完成</h2>
            <p>模拟安装已结束，未更改电脑上的文件。</p>
          </div>
          <div class="setup-actions"><button type="button" class="setup-primary">完成</button></div>`;
        const done = find(".setup-primary");
        done.onclick = close;
        done.focus();
      }
    }
    updateProgress();
    timer = setInterval(updateProgress, 40);
  };

  document.body.append(dialog);
  dialog.showModal();
}
