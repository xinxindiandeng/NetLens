/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 总渲染 render()、toast、滚动与焦点恢复
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 11. 交互与渲染调度
 * ========================================================================= */
function syncBar(){
  document.querySelectorAll('#seg-platform button').forEach(b => b.classList.toggle('on', b.dataset.value === state.platform));
  document.querySelectorAll('#seg-page button').forEach(b => b.classList.toggle('on', b.dataset.value === state.page));
  const th = document.getElementById('themeBtn');
  if (th){
    const pref = state.themePref || 'light';
    th.textContent = '主题：' + themePrefLabel(pref);
    th.dataset.pref = pref;
    th.title = pref === 'system'
      ? '跟随系统（当前' + (state.theme === 'dark' ? '暗色' : '亮色') + '）· 点击切换为亮色'
      : (pref === 'light' ? '点击切换：暗色 → 跟随系统' : '点击切换：跟随系统 → 亮色');
  }
  syncAccentPick();
  syncSimBar();
}
/* v3.22：原型外壳「演示控制条」（#simBar，非产品 UI）——按钮文案与实时统计随重绘/引擎推进更新 */
function syncSimBar(){
  const bar = document.getElementById('simBar');
  if (!bar) return;
  const on = !!state.capturing;
  const tg = document.getElementById('simToggle');
  if (tg){
    tg.textContent = on ? '暂停模拟' : '继续模拟';
    tg.classList.toggle('on', on);
    tg.setAttribute('aria-pressed', on ? 'true' : 'false');
    tg.title = on ? '暂停当前通道的动态模拟（单步仍可推进一轮）' : '继续当前通道的动态模拟';
  }
  const sp = document.getElementById('simSpeed');
  if (sp) sp.textContent = '倍速 ' + (CAP_ENGINE.speed || 1) + '×';
  const st = document.getElementById('simStat');
  if (st){
    const s = CAP_ENGINE.stats[state.captureMode] || { packets:0, bytes:0, filtered:0 };
    st.textContent = MODE_LABEL[state.captureMode] + '通道 · ' + (on ? '模拟采集中' : '已暂停')
      + ' · 每 ' + CAP_ENGINE.intervalMs + ' ms/批 · 本轮 +' + s.packets + ' 包 / ' + (s.bytes / 1024).toFixed(1) + ' KB'
      + (s.filtered ? ' · BPF 过滤 ' + s.filtered : '');
  }
}
/* v3.15：外壳强调色预设点（默认 = 平台主色，其余 6 个预设覆盖 accent 系列令牌） */
function syncAccentPick(){
  const box = document.getElementById('accentPick');
  if (!box) return;
  if (!box.children.length){
    box.innerHTML = ACCENT_PRESETS.map(a => '<button class="accent-dot" data-act="accent" data-value="' + a.id + '" title="强调色：' + esc(a.name) + '" aria-label="强调色：' + esc(a.name) + '"></button>').join('');
  }
  const cur = state.accent || '';
  Array.from(box.children).forEach(b => {
    const id = b.dataset.value || '';
    const ap = accentPreset(id), c = ap && ap[state.theme];
    b.classList.toggle('on', id === cur);
    b.setAttribute('aria-pressed', id === cur ? 'true' : 'false');
    if (id && c) b.style.background = c.accent;
  });
}
/* v3.15：偏好为「跟随系统」时，系统亮暗切换即重渲染 */
if (typeof window !== 'undefined' && window.matchMedia){
  try {
    window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => {
      if (state.themePref === 'system') render();
    });
  } catch (e) {}
}

/* v3.21：Toast 浮条（对齐 src MainWindow.OnNotified）——右下角堆叠、最多同屏 3 条、4 秒后自动移除；
 * 分级配色：info 中性 / success 绿 / warning 琥珀 / error 红；历史仍由日志面板承载 */
const TOAST_MAX = 3;
const TOAST_MS = 4000;
function toast(msg, level){
  const el = document.getElementById('toast');
  if (!el || !msg) return;
  el.classList.add('toast-host');
  el.setAttribute('aria-live', 'polite');
  const card = document.createElement('div');
  card.className = 'toast-card ' + (level || 'info');
  card.textContent = String(msg);
  el.appendChild(card);
  while (el.children.length > TOAST_MAX) el.removeChild(el.firstChild);
  setTimeout(() => { if (card.parentNode === el) el.removeChild(card); }, TOAST_MS);
}

/* v3.11：横向溢出容器标记 .hx（抓手光标 + 拖动平移 + 无纵向滚动时滚轮转横向）；
 * 容器清单与 layout/components/dialogs/capture 里统一滚动条样式的选择器保持一致 */
const HSCROLL_SEL = '.pkt-list,.dock-body,.dlg-body,.pk-list,.detail,.diag,.wx,.wx-table-wrap,.binv-pane,.m-scroll,.ms-list,.ms-body,.dr-body,.ctx-menu,.ctx-sheet-list,'
  + '.toolbar,.filterbar,.sessbar,.statusbar,.targetbar,.nic-views,.nic-subs,.dock-foot,.tool-out,.logbox,.cfg-pane,.m-binv-actions,.bin-m-opts,.cmp pre,'
  + '.et-nav,.et-query,.et-foot,.et-inspect-body,.pt-tree,.eth-pane,.dock-tabs,.fb-tabs,.fb-views,.fb-listfilter,.seq-scroll';
function markOverflowScroll(root){
  const scope = root || document.getElementById('stage');
  if (!scope) return;
  scope.querySelectorAll(HSCROLL_SEL).forEach(el => {
    const over = el.clientWidth > 0 && el.scrollWidth > el.clientWidth + 1;
    el.classList.toggle('hx', over);
  });
}
let overflowRaf = 0;
window.addEventListener('resize', () => {
  if (overflowRaf) return;
  overflowRaf = requestAnimationFrame(() => { overflowRaf = 0; markOverflowScroll(); });
});

function render(){
  applyTokens();
  /* v3.21：界面缩放（Ctrl+= / Ctrl+- / Ctrl+0，档位与 src UiZoom 一致；整页缩放含外壳与舞台） */
  if (typeof document !== 'undefined' && document.body){
    document.body.style.zoom = String(state.zoom || 1);
  }
  const stage = document.getElementById('stage');
  /* 记录滚动与焦点，重渲染后恢复，避免交互时“跳回顶部 / 输入失焦” */
  const scroll = {};
  stage.querySelectorAll('[data-scroll]').forEach(el => { scroll[el.dataset.scroll] = { top: el.scrollTop, left: el.scrollLeft }; });
  const af = document.activeElement;
  const focusKey = af && af.dataset ? af.dataset.focus : null;
  /* v3.26：焦点原在双栏清单项上时，重渲染后把焦点交回新的选中项（↑/↓ 连续切换不丢焦点） */
  const focusItem = !!(af && af.classList && af.classList.contains('dp-item'));
  let focusSel = null;
  if (focusKey && typeof af.setSelectionRange === 'function'){
    try { focusSel = [af.selectionStart, af.selectionEnd]; } catch (e) {}
  }

  stage.innerHTML = META[state.platform].desktop ? renderDesktop() : renderMobile();
  document.getElementById('spec').innerHTML = renderSpec();
  syncBar();

  for (const k in scroll){
    const el = stage.querySelector('[data-scroll="' + k + '"]');
    if (el){ el.scrollTop = scroll[k].top; el.scrollLeft = scroll[k].left; }
  }
  if (focusKey){
    const el = stage.querySelector('[data-focus="' + focusKey + '"]');
    if (el){
      el.focus();
      if (focusSel){
        const a = Math.min(focusSel[0], el.value.length), b = Math.min(focusSel[1], el.value.length);
        try { el.setSelectionRange(a, b); } catch (e) {}
      }
    }
  } else if (focusItem){
    const it = stage.querySelector('.dp-item.on');
    if (it) it.focus();
  }
  markOverflowScroll(stage);
  positionToolMenus(stage);
}
/* v3.13：.toolbar 为横向可滚动容器（overflow-x:auto 会同时裁剪纵向溢出），
 * 展开的二级菜单 .pmenu-pop 改为 position:fixed 并按触发按钮定位，保证浮层完整可见。 */
function positionToolMenus(root){
  const scope = root || document.getElementById('stage');
  if (!scope) return;
  const pop = scope.querySelector('.toolbar .pmenu-pop');
  if (!pop) return;
  const btn = pop.parentElement.querySelector('.pmenu > .tool');
  if (!btn) return;
  pop.classList.add('pop-fix');
  const b = btn.getBoundingClientRect();
  const w = pop.offsetWidth || 140, h = pop.offsetHeight || 0;
  let left = Math.max(8, Math.min(b.left, window.innerWidth - w - 8));
  let top = b.bottom + 4;
  if (h && top + h > window.innerHeight - 8) top = Math.max(8, b.top - h - 4);
  pop.style.left = left + 'px';
  pop.style.top = top + 'px';
}
