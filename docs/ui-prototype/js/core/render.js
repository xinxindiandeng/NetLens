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
}
