/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 事件委托、键盘快捷键、字节选区、直达参数与初始化
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 12. v2.9 交互辅助：菜单键盘导航 / 字节选区 / 查看器切换
 * ========================================================================= */
let suppressNextClick = false;   /* 移动端长按触发动作表后，吞掉松手时紧跟的合成 click */
function binClearSel(){ const b = state.binv; b.selStart = null; b.selEnd = null; b.anchor = null; }

function binSetFromElement(el){
  const b = state.binv;
  if (!b.open || b.pktId == null) return;
  const pkt = PACKETS.find(p => p.seq === b.pktId);
  if (!pkt) return;
  const key = el.dataset.key;
  if (key === 'bpr'){
    const n = Number(el.dataset.value);
    if (b.bytesPerRow === n) return;
    b.bytesPerRow = n;
    binClearSel();                 /* 改行宽：行布局变化，清空选区（B3） */
    render();
    return;
  }
  if (key === 'upper'){ b.upper = !b.upper; render(); return; }
  if (key === 'spaced'){
    b.spaced = b.spaced === false;   /* 默认 true：每字节 2 位十六进制 + 1 个空格 */
    render();
    return;
  }
  if (key === 'offsetBase'){ b.offsetBase = b.offsetBase === 16 ? 10 : 16; render(); return; }
  if (key === 'regions'){ b.showRegions = !b.showRegions; render(); return; }
  if (key === 'reveal'){
    state.revealDecrypted = !state.revealDecrypted;
    const cur = buildSources(pkt).find(s => s.key === b.source);
    if (state.revealDecrypted){
      toast('已开启明文显示：仅本机显示，不写日志/诊断包/崩溃报告（B5）');
    } else if (!cur || !cur.available){
      b.source = 'raw'; binClearSel();
      b.notes = notesFor(b.pktId, b.source);
      recomputeFind(resolveView(pkt));
      toast('已关闭明文显示：来源回退为原始帧，选区已清空');
    }
    render();
    return;
  }
}

function copyFromViewer(fmt){
  const b = state.binv;
  if (!b.open || b.pktId == null) return;
  const pkt = PACKETS.find(p => p.seq === b.pktId);
  if (!pkt) return;
  const view = resolveView(pkt), data = view.data;
  if (!data.length){ toast('当前来源暂无可复制字节'); return; }
  const sel = hexSelRange();
  const r = sel || [0, Math.min(data.length - 1, 255)];
  const text = formatSlice(data, r[0], r[1], fmt, view.effKey);
  const names = { hex:'Hex（带偏移）', text:'文本' };
  copyText(text, '已复制' + (sel ? '选区' : '窗口前 256 字节') + ' ' + (names[fmt] || fmt) + '（' + (r[1] - r[0] + 1) + ' 字节 · 原型示意）');
}

/* 单击选 1 字节；Shift+单击以首次落点为基准扩选（同一 ByteSelection 坐标，B1） */
function selectByteRange(off, len, extend){
  const b = state.binv;
  if (!b.open) return;
  const last = off + Math.max(1, len) - 1;
  if (extend && b.anchor != null){
    b.selStart = Math.min(b.anchor, off);
    b.selEnd = Math.max(b.anchor, last);
  } else {
    b.anchor = off; b.selStart = off; b.selEnd = last;
  }
  paintHexSelection();
}

function moveMenuHl(dir){
  const m = state.menu;
  const items = (m.items || []).filter(it => !it.sep && it.enabled !== false);
  if (!items.length) return;
  let i = items.findIndex(it => it._i === m.hl);
  if (dir === 'home') i = 0;
  else if (dir === 'end') i = items.length - 1;
  else if (i < 0) i = dir > 0 ? 0 : items.length - 1;
  else i = (i + dir + items.length) % items.length;
  m.hl = items[i]._i;
  const root = document.querySelector('#stage .ctx-menu, #stage .ctx-sheet');
  if (!root) return;
  root.querySelectorAll('.ctx-item, .ctx-m-item').forEach(el => {
    const on = Number(el.dataset.idx) === m.hl;
    el.classList.toggle('hl', on);
    if (on && root.classList.contains('ctx-menu')) el.focus();
  });
  const cur = root.querySelector('.ctx-item.hl');
  if (cur && cur.scrollIntoView) cur.scrollIntoView({ block:'nearest', inline:'nearest' });
}

/* =========================================================================
 * 13. 事件绑定（click / change / contextmenu / 长按 / 键盘）
 * ========================================================================= */
document.addEventListener('click', e => {
  if (suppressNextClick){ suppressNextClick = false; e.preventDefault(); e.stopPropagation(); return; }
  /* v3.5：点工具菜单以外收起二级菜单（同一次点击的其它动作照常执行） */
  const outsideMenu = state.menuGroup && !(e.target.closest && e.target.closest('.pmenu'));
  if (outsideMenu) state.menuGroup = null;
  const el = e.target.closest('[data-act]');
  if (!el){ if (outsideMenu) render(); return; }
  const act = el.dataset.act;
  /* v3.0 工作台动作统一路由到 doPanelAction（§26.4），避免在 switch 里堆 18 面板分支 */
  if (doPanelAction(act, el)) return;
  switch (act){
    case 'platform': setPlatform(el.dataset.value); break;
    case 'page': setPage(el.dataset.value); break;
    case 'theme': cycleTheme(); break;
    case 'accent': state.accent = el.dataset.value || ''; render(); toast('强调色：' + accentPreset(state.accent).name); break;
    case 'select-packet':
      state.detailId = Number(el.dataset.id);
      state.detailOpen = true;
      render();
      break;
    case 'close-detail': state.detailOpen = false; render(); break;
    case 'toggle-app': toggleApp(el.dataset.app); break;
    case 'remove-app': removeApp(el.dataset.app); break;
    case 'clear-apps': state.selectedApps = []; render(); break;
    case 'apply-apps': applyApps(); break;
    case 'close-apps':
      /* v3.5：桌面端只是收起应用页内的选择器；移动端选择器本身是整页，回落工作台 */
      if (META[state.platform].desktop) state.appPicker = false; else state.page = 'workspace';
      render(); break;
    case 'toggle-capture':
      if (!state.capturing && readonlySession()){ toast('历史会话只读：请先新建会话再采集'); break; }
      state.capturing = !state.capturing;
      CHANNELS[state.captureMode].capturing = state.capturing;
      render();
      toast(MODE_LABEL[state.captureMode] + '通道' + (state.capturing ? '已开始采集' : '已停止采集') + '（其他通道不受影响）');
      break;

    /* ---- v2.9 上下文菜单 ---- */
    case 'open-menu': {
      const id = Number(el.dataset.id);
      const trigger = el.dataset.trigger || 'OverflowButton';
      const desk = META[state.platform].desktop;
      let x = 0, y = 0;
      if (desk){
        const deck = document.querySelector('#stage .deck-desktop');
        if (!deck) break;
        const dr = deck.getBoundingClientRect(), br = el.getBoundingClientRect();
        /* 菜单右缘与 ⋯ 按钮右缘对齐，向下展开；坐标相对 .deck-desktop（与 .win 同区域） */
        x = br.right - dr.left - 270;
        y = br.bottom - dr.top + 4;
      }
      openMenu(id, 'packet', x, y, trigger);
      break;
    }
    case 'ctx-item': {
      const idx = Number(el.dataset.idx);
      const it = state.menu.items.find(x => !x.sep && x._i === idx);
      if (it && it.enabled !== false) runMenuCommand(it);
      break;
    }
    case 'ctx-close': closeMenu(); break;

    /* ---- v2.9 包字节 / 文本查看器 ---- */
    case 'open-bin': openBin(Number(el.dataset.id), 'raw'); break;
    case 'bin-close': closeBin(); break;
    case 'bin-set': binSetFromElement(el); break;
    case 'bin-copy': copyFromViewer(el.dataset.fmt || 'hex'); break;
    case 'bin-save': {
      const r = hexSelRange();
      toast('原型示意：保存 .bin（ExportDataUseCase · ' + (r ? '选区 ' + (r[1] - r[0] + 1) + ' 字节' : '当前来源整窗') + ' · 64KB 分块）');
      break;
    }
    case 'hex-byte': selectByteRange(Number(el.dataset.off), 1, e.shiftKey); break;
    case 'hex-char': selectByteRange(Number(el.dataset.off), Number(el.dataset.len || 1), e.shiftKey); break;
    case 'bin-query': toast('原型示意：知识助手按选区/协议分区定位查询（QueryPacketKnowledgeUseCase · 离线引用式回答）'); break;
    case 'bin-draft': toast('原型示意：用当前选区生成改包草案（ModifyTrafficUseCase.Plan 预填 ReplaceRange · 仍需校验/预览/确认）'); break;
    case 'bin-find-open': openFind(); break;
    case 'bin-find-close': closeFind(); break;
    case 'bin-find-next': findStep(1); break;
    case 'bin-find-prev': findStep(-1); break;
    case 'bin-find-mode': {
      const b = state.binv; if (!b.open) break;
      b.find.mode = el.dataset.mode || 'auto'; b.find.idx = 0;
      const pkt = PACKETS.find(p => p.seq === b.pktId);
      if (pkt){ const view = resolveView(pkt); recomputeFind(view); if (b.find.hits.length){ const h = b.find.hits[0]; b.anchor = h.start; b.selStart = h.start; b.selEnd = h.start + h.len - 1; } }
      render(); scrollCurrentHit();
      const inp = document.querySelector('#stage [data-role="bin-find"]'); if (inp) inp.focus();
      break;
    }
    case 'bin-note-add': addNoteStart(); break;
    case 'bin-note-save': saveNote(); break;
    case 'bin-note-cancel': cancelNote(); break;
    case 'bin-note-jump': jumpNote(Number(el.dataset.idx)); break;
    case 'bin-sel-action': {
      const b = state.binv;
      if (b.pktId == null) break;
      if (!hexSelRange()){ toast('请先点击字节或字符选择，再打开选区操作'); break; }
      openMenu(b.pktId, 'payload', 0, 0, 'OverflowButton');
      break;
    }
    case 'toast': toast(el.dataset.msg || '原型示意'); break;
    default: break;
  }
});

/* v3.0：面板内 [data-field] 输入统一写回（路径见 FIELD_ROOTS），不逐个 input 绑定 */
document.addEventListener('change', e => {
  /* v3.1：会话改名（失焦或 Enter 触发 change，即改即生效） */
  const nameEl = e.target.closest ? e.target.closest('[data-role="sess-name"]') : null;
  if (nameEl){
    const s = curSession(), v = nameEl.value.trim();
    if (v && v !== s.name){ s.name = v; render(); toast('会话已重命名：' + v); }
    return;
  }
  const el = e.target.closest ? e.target.closest('[data-field]') : null;
  if (!el){
    /* v3.12：网卡过滤表达式面板的「每页条数」下拉；v3.13：应用 / Web 同步 */
    const ps = e.target.closest ? e.target.closest('[data-role="nic-pagesize"]') : null;
    if (ps){ state.nicPageSize = Number(ps.value) || 100; state.nicPage = 1; render(); return; }
    const ts = e.target.closest ? e.target.closest('[data-role="txn-pagesize"]') : null;
    if (ts){ state.txnPageSize = Number(ts.value) || 100; state.txnPage = 1; render(); }
    return;
  }
  setField(el.dataset.field, el.type === 'checkbox' ? el.checked : el.value);
  if (state.dialog === 'config') state.cfgDirty = true;   /* 配置中心脏标记（保存后清零） */
  render();
});

/* 查看器下拉框：切换字节来源 / 文本编码（两者都会清空选区并重算回退） */
document.addEventListener('change', e => {
  const el = e.target.closest ? e.target.closest('[data-role="bin-source"], [data-role="bin-encoding"]') : null;
  if (!el) return;
  const b = state.binv;
  if (!b.open || b.pktId == null) return;
  const pkt = PACKETS.find(p => p.seq === b.pktId);
  if (!pkt) return;
  if (el.dataset.role === 'bin-source'){
    const src = buildSources(pkt).find(s => s.key === el.value);
    if (!src || !src.available){
      toast('来源不可用：' + ((src && src.reason) || '未知原因'));
      render();
      return;
    }
    b.source = src.key; binClearSel();
    b.notes = notesFor(b.pktId, b.source);
    recomputeFind(resolveView(pkt));
    render();
    if (src.requiresReveal) toast('已切换到解密明文：仅本机显示，不写日志/诊断包/崩溃报告（B5）');
    return;
  }
  if (b.encoding === el.value) return;
  b.encoding = el.value; binClearSel(); render();
});

/* 桌面右键：包行 → 包菜单；字节/字符 → 选区菜单（落点不在选区内则先选中落点，B1/B3） */
document.addEventListener('contextmenu', e => {
  const desk = META[state.platform].desktop;
  const host = e.target.closest ? e.target.closest('.hb, .tc, .pkt-row, .pkt-card') : null;
  if (!desk){
    /* 移动端：长按由 500ms 计时器与底部动作表接管；原生 contextmenu 只做兜底（阻止系统菜单） */
    if (host && host.classList.contains('pkt-card')){
      e.preventDefault();
      if (!state.menu.open) openMenu(Number(host.dataset.id), 'packet', 0, 0, 'LongPress');
    }
    return;
  }
  if (!host){
    if (state.menu.open){ e.preventDefault(); closeMenu(); }
    return;
  }
  e.preventDefault();
  const deck = document.querySelector('#stage .deck-desktop');
  if (!deck) return;
  const dr = deck.getBoundingClientRect();
  if (host.classList.contains('hb') || host.classList.contains('tc')){
    const b = state.binv;
    if (!b.open || b.pktId == null) return;
    const off = Number(host.dataset.off), len = Number(host.dataset.len || 1);
    const r = hexSelRange();
    if (!r || off < r[0] || off + len - 1 > r[1]) selectByteRange(off, len, false);
    openMenu(b.pktId, 'payload', e.clientX - dr.left, e.clientY - dr.top, 'SecondaryClick');
    return;
  }
  openMenu(Number(host.dataset.id), 'packet', e.clientX - dr.left, e.clientY - dr.top, 'SecondaryClick');
});

/* 移动端长按 500ms → 底部动作表（位移 > 8px 视为滚动，取消长按） */
let lpTimer = null, lpStart = null, lpCard = null, lpFired = false;
function cancelLongPress(){ if (lpTimer){ clearTimeout(lpTimer); lpTimer = null; } lpStart = null; lpCard = null; }
document.addEventListener('pointerdown', e => {
  if (META[state.platform].desktop) return;
  if (e.pointerType === 'mouse' && e.button !== 0) return;
  const card = e.target.closest ? e.target.closest('.pkt-card') : null;
  if (!card) return;
  cancelLongPress();
  lpCard = card; lpStart = { x:e.clientX, y:e.clientY }; lpFired = false;
  lpTimer = setTimeout(() => {
    lpTimer = null;
    if (!lpCard || state.menu.open) return;
    lpFired = true; suppressNextClick = true;
    openMenu(Number(lpCard.dataset.id), 'packet', 0, 0, 'LongPress');
  }, 500);
}, true);
document.addEventListener('pointermove', e => {
  if (!lpTimer || !lpStart) return;
  if (Math.abs(e.clientX - lpStart.x) > 8 || Math.abs(e.clientY - lpStart.y) > 8) cancelLongPress();
}, true);
document.addEventListener('pointerup', () => {
  if (lpFired){
    /* 松手后浏览器会补发一次合成 click（落点已是动作表遮罩），在冒泡到 click 前吞掉它 */
    suppressNextClick = true;
    setTimeout(() => { suppressNextClick = false; }, 80);
  }
  cancelLongPress();
}, true);
document.addEventListener('pointercancel', () => { cancelLongPress(); }, true);

/* =========================================================================
 * v3.10：抓包列表表头拖拽调列宽（双击恢复默认；表格超宽由 .pkt-list 横向滚动）
 *  - 列宽按表键存 state.colWidths[key][idx]，重渲染保持；
 *  - 拖拽开始时把当前实际渲染宽度固化为显式像素宽（表格可能被 min-width:100% 拉伸），
 *    之后只改目标列与表格总宽，保证拖动跟手、不跳列。
 * ========================================================================= */
let colDrag = null;
function materializeTableCols(key, table){
  const ths = Array.from(table.querySelectorAll('thead th'));
  if (!ths.length) return [];
  const widths = ths.map(th => Math.max(36, Math.round(th.getBoundingClientRect().width)));
  state.colWidths[key] = widths;
  ths.forEach((th, i) => {
    const col = table.querySelector('col[data-col="' + key + ':' + i + '"]');
    if (col) col.style.width = widths[i] + 'px';
  });
  table.style.width = widths.reduce((a, b) => a + b, 0) + 'px';
  return widths;
}
function applyTableColWidth(key, table, idx, width){
  const widths = (state.colWidths[key] || tableColWidths(key)).slice();
  widths[idx] = Math.max(36, Math.round(width));
  state.colWidths[key] = widths;
  const col = table.querySelector('col[data-col="' + key + ':' + idx + '"]');
  if (col) col.style.width = widths[idx] + 'px';
  table.style.width = widths.reduce((a, b) => a + b, 0) + 'px';
}
document.addEventListener('pointerdown', e => {
  const handle = e.target && e.target.closest ? e.target.closest('.col-resize') : null;
  if (!handle) return;
  const spec = String(handle.dataset.resize || '').split(':');
  if (spec.length !== 2) return;
  const key = spec[0], idx = Number(spec[1]);
  const th = handle.closest('th');
  const table = handle.closest('table');
  if (!th || !table || !TABLE_COLS[key] || !(idx >= 0)) return;
  e.preventDefault();
  e.stopPropagation();
  const widths = materializeTableCols(key, table);
  colDrag = { key, idx, table, th, startX: e.clientX, startWidth: widths[idx] };
  th.classList.add('resizing');
  document.documentElement.classList.add('col-resizing');
}, true);
document.addEventListener('pointermove', e => {
  if (!colDrag) return;
  e.preventDefault();
  applyTableColWidth(colDrag.key, colDrag.table, colDrag.idx, colDrag.startWidth + (e.clientX - colDrag.startX));
});
function endColDrag(){
  if (!colDrag) return;
  if (colDrag.th) colDrag.th.classList.remove('resizing');
  document.documentElement.classList.remove('col-resizing');
  colDrag = null;
}
document.addEventListener('pointerup', endColDrag, true);
document.addEventListener('pointercancel', endColDrag, true);
/* 双击列分隔条：该列恢复默认宽度 */
document.addEventListener('dblclick', e => {
  const handle = e.target && e.target.closest ? e.target.closest('.col-resize') : null;
  if (!handle) return;
  const spec = String(handle.dataset.resize || '').split(':');
  if (spec.length !== 2) return;
  const key = spec[0], idx = Number(spec[1]);
  const table = handle.closest('table');
  if (!table || !TABLE_COLS[key]) return;
  const widths = tableColWidths(key).slice();
  widths[idx] = TABLE_COLS[key][idx];
  state.colWidths[key] = widths;
  applyTableColWidth(key, table, idx, widths[idx]);
  toast('已恢复该列默认宽度');
});

/* =========================================================================
 * v3.11：横向溢出面板拖动平移 + 滚轮转横向（.hx 由 render.js 按实际溢出标记）
 *  - 鼠标 / 笔按住可横向拖动：表头、空白、行都可拖；位移超过 4px 才进入平移并吞掉紧随的 click；
 *  - 列宽手柄、输入框、按钮、链接不参与；触摸交给浏览器原生滚动。
 * ========================================================================= */
let panDrag = null;
const PAN_SKIP = '.col-resize,input,select,textarea,button,a,.ctx-item,.ctx-m-item';
document.addEventListener('pointerdown', e => {
  if (e.pointerType === 'touch' || e.button !== 0) return;
  if (e.target && e.target.closest && e.target.closest(PAN_SKIP)) return;
  const el = e.target && e.target.closest ? e.target.closest('.hx') : null;
  if (!el || el.scrollWidth <= el.clientWidth + 1) return;
  panDrag = { el, x: e.clientX, left: el.scrollLeft, moved: false };
}, true);
document.addEventListener('pointermove', e => {
  if (!panDrag) return;
  const dx = e.clientX - panDrag.x;
  if (!panDrag.moved){
    if (Math.abs(dx) < 4) return;
    panDrag.moved = true;
    panDrag.el.classList.add('panning');
    document.documentElement.classList.add('h-panning');
  }
  e.preventDefault();
  panDrag.el.scrollLeft = panDrag.left - dx;
}, true);
function endPanDrag(){
  if (!panDrag) return;
  if (panDrag.moved){
    panDrag.el.classList.remove('panning');
    document.documentElement.classList.remove('h-panning');
    /* 拖动结束松手会补发一次 click：吞掉它，避免误选包 / 误触发按钮 */
    suppressNextClick = true;
    setTimeout(() => { suppressNextClick = false; }, 60);
  }
  panDrag = null;
}
document.addEventListener('pointerup', endPanDrag, true);
document.addEventListener('pointercancel', endPanDrag, true);
/* 只有横向溢出、没有纵向滚动时，普通滚轮转为横向滚动（工具条 / 状态栏 / 单行表格） */
document.addEventListener('wheel', e => {
  if (e.ctrlKey) return;
  const el = e.target && e.target.closest ? e.target.closest('.hx') : null;
  if (!el) return;
  if (el.scrollWidth <= el.clientWidth + 1) return;
  if (el.scrollHeight > el.clientHeight + 1) return;
  if (Math.abs(e.deltaY) <= Math.abs(e.deltaX)) return;
  el.scrollLeft += e.deltaY;
  e.preventDefault();
}, { passive: false });

/* 搜索框 / 查看器查找框：输入时过滤或查找；输入法组合中不重渲染（避免打断中文 IME 组合） */
let composing = false;
document.addEventListener('compositionstart', e => {
  if (e.target && e.target.closest && e.target.closest('[data-role="app-search"], [data-role="picker-search"], [data-role="nic-query"], [data-role="txn-query"], [data-role="proc-query"], [data-role="bin-find"], [data-role="bin-note-input"], [data-role="dp-filter"]')) composing = true;
});
document.addEventListener('compositionend', e => {
  const t = e.target;
  if (!t || !t.closest) return;
  if (t.closest('[data-role="app-search"]')){
    composing = false;
    state.appQuery = t.value;
    render();
  } else if (t.closest('[data-role="picker-search"]')){
    composing = false;
    state.pickerQuery = t.value;
    render();
  } else if (t.closest('[data-role="nic-query"]')){
    composing = false;
    state.nicQuery = t.value; state.nicPage = 1;
    render();
  } else if (t.closest('[data-role="txn-query"]')){
    composing = false;
    state.txnQuery = t.value; state.txnPage = 1;
    render();
  } else if (t.closest('[data-role="proc-query"]')){
    composing = false;
    state.procQuery = t.value;
    render();
  } else if (t.closest('[data-role="dp-filter"]')){
    /* v3.26：双栏左清单过滤（按面板 id 存 state.dpQuery） */
    composing = false;
    if (!state.dpQuery) state.dpQuery = {};
    state.dpQuery[t.dataset.panel || ''] = t.value;
    render();
  } else if (t.closest('[data-role="bin-find"]')){
    composing = false;
    applyFindInput(t);
  } else if (t.closest('[data-role="bin-note-input"]')){
    composing = false;
    if (state.binv.noteDraft) state.binv.noteDraft.text = t.value;
  }
});
document.addEventListener('input', e => {
  const t = e.target;
  if (!t || !t.closest) return;
  const srch = t.closest('[data-role="app-search"]');
  if (srch){
    if (composing) return;
    state.appQuery = srch.value;
    render();
    return;
  }
  const pks = t.closest('[data-role="picker-search"]');
  if (pks){
    if (composing) return;
    state.pickerQuery = pks.value;
    render();
    return;
  }
  const nq = t.closest('[data-role="nic-query"]');
  if (nq){
    if (composing) return;
    state.nicQuery = nq.value; state.nicPage = 1;
    render();
    return;
  }
  const tq = t.closest('[data-role="txn-query"]');
  if (tq){
    if (composing) return;
    state.txnQuery = tq.value; state.txnPage = 1;
    render();
    return;
  }
  const pq = t.closest('[data-role="proc-query"]');
  if (pq){
    if (composing) return;
    state.procQuery = pq.value;
    render();
    return;
  }
  const mq = t.closest('[data-role="m-query"]');
  if (mq){
    /* v3.17：移动端搜索词，列表与「显示 N / M」随输入即时更新 */
    if (composing) return;
    state.mQuery = mq.value;
    render();
    return;
  }
  const dpf = t.closest('[data-role="dp-filter"]');
  if (dpf){
    /* v3.26：面板双栏左清单过滤框（实时过滤，重渲染后经 data-focus 恢复焦点与光标） */
    if (composing) return;
    if (!state.dpQuery) state.dpQuery = {};
    state.dpQuery[dpf.dataset.panel || ''] = dpf.value;
    render();
    return;
  }
  const ck = t.closest('[data-role="cmdk-q"]');
  if (ck){
    if (composing) return;
    state.cmdQuery = ck.value; state.cmdIndex = 0;
    render();
    return;
  }
  const fnd = t.closest('[data-role="bin-find"]');
  if (fnd){
    if (composing) return;
    applyFindInput(fnd);
    return;
  }
  const nt = t.closest('[data-role="bin-note-input"]');
  if (nt){
    if (state.binv.noteDraft) state.binv.noteDraft.text = nt.value;  /* 备注输入不重渲染，保持光标 */
    return;
  }
});

/* 键盘：菜单导航（↑/↓/Home/End/Enter/Esc）· Esc 逐层关闭 · Ctrl+Shift+B 字节视图 · Shift+F10 / Menu 键开菜单
 * v2.9.1：查看器内 Ctrl/⌘+F 打开查找、F3/Shift+F3 上一下、查找框 Enter/Shift+Enter、备注框 Enter 保存 / Esc 取消 */
document.addEventListener('keydown', e => {
  const t = e.target;
  const typing = t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable);

  /* v3.21：改键捕获优先于其它按键（Esc 取消 / 单独修饰键忽略 / 组合走 TrySet） */
  if (state.rebind){ shortcutCaptureKey(e); return; }

  /* v3.21：全局快捷键按当前映射分发（改键立即生效；Ctrl 与 ⌘ 等价）。
   * 模态对话框 / 复杂面板弹窗打开时不抢键（改键弹窗已在上面单独处理），Esc 仍由下方逐层关闭逻辑处理 */
  if (!state.dialog && !state.panelDialog && e.key !== 'Escape'){
    const sc = shortcutMatchEvent(e);
    if (sc){
      e.preventDefault();
      shortcutRun(sc);
      return;
    }
  }

  /* 查看器查找框 / 备注输入框的局部按键（先于全局处理，避免 Enter 误触菜单、Esc 直接关查看器） */
  if (t && t.closest){
    if (t.closest('[data-role="bin-find"]')){
      if (e.key === 'Enter'){ e.preventDefault(); e.stopPropagation(); findStep(e.shiftKey ? -1 : 1); return; }
      if (e.key === 'Escape'){ e.preventDefault(); e.stopPropagation(); closeFind(); return; }
      if (e.key === 'F3'){ e.preventDefault(); e.stopPropagation(); findStep(e.shiftKey ? -1 : 1); return; }
      if ((e.ctrlKey || e.metaKey) && (e.key === 'f' || e.key === 'F')){
        e.preventDefault(); e.stopPropagation();
        try { t.select(); } catch (err) {}
        return;
      }
      return;
    }
    if (t.closest('[data-role="bin-note-input"]')){
      if (e.key === 'Enter' && !e.shiftKey && !e.isComposing){ e.preventDefault(); e.stopPropagation(); saveNote(); return; }
      if (e.key === 'Escape'){ e.preventDefault(); e.stopPropagation(); cancelNote(); return; }
      return;
    }
    /* v3.12：过滤表达式回车 = 查找（输入法组合中不拦截）；v3.13：应用 / Web 同步 */
    if (t.closest('[data-role="nic-query"]')){
      if (e.key === 'Enter' && !e.isComposing){ e.preventDefault(); e.stopPropagation(); doPanelAction('nic-find', t); return; }
      return;
    }
    if (t.closest('[data-role="txn-query"]')){
      if (e.key === 'Enter' && !e.isComposing){ e.preventDefault(); e.stopPropagation(); doPanelAction('txn-find', t); return; }
      return;
    }
    if (t.closest('[data-role="proc-query"]')){
      if (e.key === 'Enter'){ e.preventDefault(); e.stopPropagation(); return; }
      return;
    }
    if (t.closest('[data-role="dp-filter"]')){
      /* v3.26：清单过滤框 Enter 不提交（已实时过滤）；Esc 有词先清空，无词交给下方逐层关闭 */
      if (e.key === 'Enter'){ e.preventDefault(); e.stopPropagation(); return; }
      if (e.key === 'Escape' && t.value){
        e.preventDefault(); e.stopPropagation();
        if (!state.dpQuery) state.dpQuery = {};
        state.dpQuery[t.dataset.panel || ''] = '';
        render(); return;
      }
    }
  }

  /* v3.14：命令面板（Ctrl/⌘+K 开关已由 v3.21 全局快捷键映射分发）；打开时 ↑/↓ 选择、Enter 执行、Esc 关闭 */
  if (state.cmdOpen){
    if (e.key === 'Escape'){ e.preventDefault(); state.cmdOpen = false; state.cmdQuery = ''; render(); return; }
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp'){
      e.preventDefault();
      const list = cmdkFiltered();
      if (list.length){
        const cur = Math.min(Math.max(0, state.cmdIndex), list.length - 1);
        state.cmdIndex = (cur + (e.key === 'ArrowDown' ? 1 : -1) + list.length) % list.length;
        render();
        const on = document.querySelector('#stage .cmdk-item.on');
        if (on && on.scrollIntoView) on.scrollIntoView({ block:'nearest' });
      }
      return;
    }
    if (e.key === 'Enter' && !e.isComposing){
      e.preventDefault();
      const list = cmdkFiltered();
      const c = list[Math.min(Math.max(0, state.cmdIndex), list.length - 1)];
      if (c) runCmdk(c.id);
      return;
    }
  }

  /* Ctrl/⌘+F：查看器打开时打开查找条（不抢占浏览器默认的页面内查找之外的行为） */
  if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey && (e.key === 'f' || e.key === 'F')){
    if (state.binv.open && !state.menu.open){
      e.preventDefault();
      if (!state.binv.find.open) openFind();
      else { const inp = document.querySelector('#stage [data-role="bin-find"]'); if (inp){ inp.focus(); try { inp.select(); } catch (err) {} } }
      return;
    }
  }
  /* F3 / Shift+F3：下一处 / 上一处（查看器打开时） */
  if (e.key === 'F3' && state.binv.open && !state.menu.open){
    e.preventDefault();
    findStep(e.shiftKey ? -1 : 1);
    return;
  }

  if (state.menu.open){
    if (e.key === 'Escape'){ e.preventDefault(); closeMenu(); return; }
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp' || e.key === 'Home' || e.key === 'End'){
      e.preventDefault();
      moveMenuHl(e.key === 'ArrowDown' ? 1 : e.key === 'ArrowUp' ? -1 : e.key === 'Home' ? 'home' : 'end');
      return;
    }
    if (e.key === 'Enter' || e.key === ' '){
      /* 焦点在菜单项上：交给按钮原生 click → ctx-item；否则按当前高亮项执行 */
      if (t && t.closest && t.closest('.ctx-menu, .ctx-sheet')) return;
      e.preventDefault();
      const it = state.menu.items.find(x => !x.sep && x._i === state.menu.hl);
      if (it && it.enabled !== false) runMenuCommand(it);
      return;
    }
    if (e.key === 'Tab'){ closeMenu(); return; }
  }

  /* v3.26：双栏左清单键盘导航——焦点在清单项上时 ↑/↓ 移动并选中（Enter / 空格走按钮原生点击） */
  if (!state.menu.open && !state.cmdOpen && !typing && (e.key === 'ArrowDown' || e.key === 'ArrowUp')){
    const curItem = t && t.closest ? t.closest('.dp-item') : null;
    if (curItem){
      const all = curItem.parentElement ? Array.prototype.slice.call(curItem.parentElement.querySelectorAll('.dp-item')) : [];
      const i = all.indexOf(curItem);
      const nxt = all[i + (e.key === 'ArrowDown' ? 1 : -1)];
      if (nxt){ e.preventDefault(); nxt.focus(); nxt.click(); }
      return;
    }
  }

  if (e.key === 'Escape'){
    if (state.menuGroup){ state.menuGroup = null; render(); return; }   /* v3.5：先收工具二级菜单 */
    if (state.dialog){ state.dialog = null; render(); return; }
    if (state.panelDialog){ state.panelDialog = null; render(); return; }   /* v3.23：复杂面板弹窗（先于底层浮层） */
    if (state.mobilePanel){ state.mobilePanel = null; render(); return; }
    if (state.binv.open){
      /* Esc 逐层关闭：查找条 → 备注编辑 → 查看器 */
      if (state.binv.find.open){ closeFind(); return; }
      if (state.binv.noteDraft){ cancelNote(); return; }
      closeBin(); return;
    }
    if (state.appPicker){ state.appPicker = false; render(); return; }   /* v3.5：先收起应用选择器 */
    if (!META[state.platform].desktop && state.detailOpen){ state.detailOpen = false; render(); return; }
    return;
  }

  /* 参考软件快捷键（§26.4 主工具栏）：F4 配置 / F6 停止 / F7 重新开始 / F8 发送 / F9 停止发送
   * （F5 当前页刷新已归入 v3.21 全局快捷键表，由 UiShortcutMap 默认键位分发，可改键） */
  if (!typing && !e.ctrlKey && !e.metaKey && !e.altKey){
    const k = e.key;
    if (k === 'F4'){ e.preventDefault(); state.dialog = 'capture'; render(); return; }
    if (k === 'F6'){
      e.preventDefault();
      state.capturing = false;
      if (!readonlySession()) CHANNELS[state.captureMode].capturing = false;   /* v3.22：同步通道态，切走再回来仍是停止 */
      render(); toast('已停止采集（F6）');
      return;
    }
    if (k === 'F7'){ e.preventDefault(); restartCapture(); return; }
    if (k === 'F8'){ e.preventDefault(); doPanelAction('sender-start', { dataset:{} }); return; }
    if (k === 'F9'){ e.preventDefault(); doPanelAction('sender-stop', { dataset:{} }); return; }
  }

  if ((e.ctrlKey || e.metaKey) && e.shiftKey && (e.key === 'B' || e.key === 'b')){
    if (typing) return;
    e.preventDefault();
    if (state.binv.open){ closeBin(); return; }
    const id = PAGE_CHANNEL[state.page] ? (state.detailId != null ? state.detailId : (PACKETS[0] && PACKETS[0].seq)) : null;
    if (id != null) openBin(id, 'raw');
    else toast('请先在抓包工作台选择一条包，再打开二进制与文本视图');
    return;
  }

  if ((e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10')) && !typing){
    if (!META[state.platform].desktop || state.binv.open) return;
    e.preventDefault();
    const row = t && t.closest ? t.closest('.pkt-row') : null;
    const id = row && row.dataset.id ? Number(row.dataset.id) : state.detailId;
    if (id == null){ toast('请先选择一条包'); return; }
    const deck = document.querySelector('#stage .deck-desktop');
    if (!deck) return;
    const dr = deck.getBoundingClientRect();
    let x = 150, y = 120;
    if (row){
      const rr = row.getBoundingClientRect();
      x = rr.left - dr.left + 28; y = rr.bottom - dr.top - 8;
    } else if (t && t.closest && t.closest('.detail')){
      const ar = t.getBoundingClientRect();
      x = Math.max(12, ar.right - dr.left - 290); y = ar.bottom - dr.top + 4;
    }
    openMenu(id, 'packet', x, y, 'Keyboard');
    return;
  }

  if ((e.key === 'Enter' || e.key === ' ') && t && t.classList && t.classList.contains('pkt-row')){
    e.preventDefault();
    state.detailId = Number(t.dataset.id);
    state.detailOpen = true;
    render();
  }
});

/* 初始化：允许通过 URL 查询直达某个平台/页面/主题，便于评审时发链接，例如
 *   netlens-ui-platforms.html?platform=harmonyos&page=diag&theme=dark
 *   v2.9 增量：&view=bin 打开当前包字节查看器；&menu=1 打开当前包上下文菜单 */
(function initFromQuery(){
  try {
    const q = new URLSearchParams(window.location.search);
    const p = q.get('platform');  if (p && TOKENS[p]) state.platform = p;
    const pg = q.get('page');     if (pg && ['workspace','apps','web','diag','wechat','tools'].includes(pg)) state.page = pg;
    const th = q.get('theme');
    if (th === 'dark' || th === 'light' || th === 'system'){ state.themePref = th; if (th !== 'system') state.theme = th; }
    const ac = q.get('accent');   if (ac && ACCENT_PRESETS.some(a => a.id === ac)) state.accent = ac;
    /* v3.0 直达：&panel=composer 切右侧功能坞；&dialog=capture 打开配置；移动端 &panel 打开全屏面板
     * v3.1 增量：&dialog=sessions 会话管理 / &dialog=config&cfg=storage 配置中心指定页签
     * v3.23：&panel 指向复杂面板（承载面 dialog）时直接以弹窗打开，便于评审发直达链接 */
    const pn = q.get('panel');
    if (pn && PANEL_BY_ID[pn]){
      if (META[state.platform].desktop && PANEL_BY_ID[pn].surface === 'dialog') state.panelDialog = pn;
      else { state.dockPanel = pn; if (META[state.platform].desktop) state.dockOpen = true; }   /* v3.25：轻量面板深链展开右侧功能坞（原先只写 dockPanel 看不到） */
    }
    const dg = q.get('dialog');   if (dg && ['capture','proxy','upstream','about','sessions','config','nic'].includes(dg)) state.dialog = dg;
    const ct = q.get('cfg');      if (ct && CFG_TABS.some(t => t[0] === ct)) state.cfgTab = ct;
    /* v3.3 直达：&mode=nic|app|web 切通道（加载该通道当前会话）；&sess=3 直达指定会话 */
    const md = q.get('mode');     if (CHANNELS[md]) loadChannel(md);
    const ss = q.get('sess');     const sess = ss && SESSIONS.find(s => s.id === Number(ss));
    if (sess) loadChannel(sess.mode, sess.id);
    /* v3.5：一页一条通道——直达通道/会话时页面跟着走；只给 page 时加载该页通道（&layout 随并排窗口一并废弃） */
    if (md || sess) state.page = pageOfChannel(state.captureMode);
    else if (PAGE_CHANNEL[state.page]) loadChannel(PAGE_CHANNEL[state.page]);
    /* v3.9：微信与小程序页深链 —— ?page=wechat&wx=flow|packages|source|links&pkg=<id>&file=<path> */
    if (state.page === 'wechat' && typeof wxApplyQuery === 'function') wxApplyQuery(q);
    const nc = q.get('nic');      if (nc && NICS.some(n => n.id === nc)) { state.nicId = nc; state.nicIds = [nc]; NIC_CFG.adapter = nc; }
    const pr = q.get('proto');    if (pr && FAMILY_BY_ID[pr]) { state.protoFocus = pr; state.toolGroup = pr; }
    const tl = q.get('tool');     if (tl && PROTO_TOOLSETS[state.toolGroup] && PROTO_TOOLSETS[state.toolGroup].some(t => t.id === tl)) state.protoTool = tl;
    const desk = META[state.platform].desktop;
    if (!desk && pn && PANEL_BY_ID[pn] && PANEL_BY_ID[pn].mobile) state.mobilePanel = pn;
    state.detailId = desk && PACKETS.length ? PACKETS[0].seq : null;
    state.detailOpen = desk && !!PAGE_CHANNEL[state.page];   /* v3.5：三个抓包页都是单窗工作台 */
    if (q.get('view') === 'bin') state._boot = 'bin';
    if (q.get('menu') === '1') state._boot = 'menu';
    if (q.get('find')) state._find = q.get('find');
    if (q.get('note')) state._note = q.get('note');
  } catch (e) {}
})();
render();
if (state._boot === 'bin' || state._boot === 'menu'){
  const pid = state.detailId != null ? state.detailId : (PACKETS[0] && PACKETS[0].seq) || 1042;
  if (state._boot === 'bin'){
    openBin(pid, 'raw');
    /* v2.9.1 直达参数：&find=45%2000（Hex/文本查找并选中首处）· &note=说明（为选区/首处命中添加备注） */
    const pkt = PACKETS.find(p => p.seq === pid);
    if (pkt && (state._find || state._note)){
      const b = state.binv;
      if (state._find){
        b.find.open = true; b.find.query = state._find; b.find.idx = 0;
        const view = resolveView(pkt); recomputeFind(view);
        if (b.find.hits.length){ const h = b.find.hits[0]; b.anchor = h.start; b.selStart = h.start; b.selEnd = h.start + h.len - 1; }
      }
      if (state._note){
        if (b.selStart == null){ b.anchor = 0; b.selStart = 0; b.selEnd = Math.min(15, Math.max(0, resolveView(pkt).data.length - 1)); }
        const arr = notesFor(pid, b.source);
        arr.push({ start:b.selStart, len:b.selEnd - b.selStart + 1, text:state._note, at:Date.now() });
        b.notes = arr;
      }
      render();
    }
  }
  else openMenu(pid, 'packet', 150, 120, 'Keyboard');
  delete state._boot; delete state._find; delete state._note;
}
