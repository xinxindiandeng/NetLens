/* 总渲染 render()、toast、滚动与焦点恢复
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 11. 交互与渲染调度
 * ========================================================================= */
function syncBar(){
  document.querySelectorAll('#seg-platform button').forEach(b => b.classList.toggle('on', b.dataset.value === state.platform));
  document.querySelectorAll('#seg-page button').forEach(b => b.classList.toggle('on', b.dataset.value === state.page));
  document.getElementById('themeBtn').textContent = state.theme === 'light' ? '主题：亮色' : '主题：暗色';
}

let toastTimer = null;
function toast(msg){
  const el = document.getElementById('toast');
  el.textContent = msg;
  el.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => el.classList.remove('show'), 2100);
}

/* v3.11：横向溢出容器标记 .hx（抓手光标 + 拖动平移 + 无纵向滚动时滚轮转横向）；
 * 容器清单与 layout/components/dialogs/capture 里统一滚动条样式的选择器保持一致 */
const HSCROLL_SEL = '.pkt-list,.dock-body,.dlg-body,.pk-list,.detail,.diag,.wx,.wx-table-wrap,.binv-pane,.m-scroll,.ms-list,.ms-body,.dr-body,.ctx-menu,.ctx-sheet-list,'
  + '.toolbar,.filterbar,.sessbar,.statusbar,.targetbar,.nic-views,.nic-subs,.dock-foot,.tool-out,.logbox,.cfg-pane,.m-binv-actions,.bin-m-opts,.cmp pre,'
  + '.et-nav,.et-query,.et-foot,.et-inspect-body,.pt-tree,.eth-pane,.dock-tabs,.fb-tabs,.fb-views,.fb-listfilter';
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
  const stage = document.getElementById('stage');
  /* 记录滚动与焦点，重渲染后恢复，避免交互时“跳回顶部 / 输入失焦” */
  const scroll = {};
  stage.querySelectorAll('[data-scroll]').forEach(el => { scroll[el.dataset.scroll] = { top: el.scrollTop, left: el.scrollLeft }; });
  const af = document.activeElement;
  const focusKey = af && af.dataset ? af.dataset.focus : null;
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
