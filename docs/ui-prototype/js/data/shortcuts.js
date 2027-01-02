/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* v3.21 全局快捷键与改键（对齐 src/NetLens.UI/UiShortcutMap.cs + ConfigPage 快捷键卡片 + MainWindow.RegisterShortcuts）
 * - 默认表 8 条与 src 一致（Id / 默认按键 / 展示名），顺序即配置中心展示顺序
 * - 改键覆盖存 localStorage（模拟 %LocalAppData%\NetLens\ui-shortcuts.json；不可用时静默降级为会话内）
 * - 校验规则与中文错误文案逐条对齐 src：Esc 不可绑定 / 无修饰键的字母数字符号键拒绝 / 与其它命令重复拒绝
 * - 改键立即生效：events.js 每次按键按当前映射分发（不走旧写死的 Ctrl+K / F5 分支） */
const SHORTCUT_STORE_KEY = 'netlens.uiShortcuts.v1';
const SHORTCUT_MOD_ORDER = ['Ctrl', 'Shift', 'Alt'];
const SHORTCUT_DEFAULTS = [
  { id:'sessions.import', key:'O', mods:['Ctrl'], label:'会话管理·导入' },
  { id:'sessions.export', key:'E', mods:['Ctrl'], label:'会话·导出' },
  { id:'page.refresh', key:'F5', mods:[], label:'当前页刷新' },
  { id:'flow.follow', key:'F', mods:['Ctrl', 'Shift'], label:'追踪流' },
  { id:'command.palette', key:'K', mods:['Ctrl'], label:'命令面板' },
  { id:'zoom.in', key:'=', mods:['Ctrl'], label:'界面·放大' },
  { id:'zoom.out', key:'-', mods:['Ctrl'], label:'界面·缩小' },
  { id:'zoom.reset', key:'0', mods:['Ctrl'], label:'界面·复位缩放' }
];
/* 界面缩放档位（对齐 src/NetLens.UI/UiZoom.cs 的 Levels） */
const SHORTCUT_ZOOM_LEVELS = [0.8, 0.9, 1.0, 1.1, 1.25, 1.5];

function shortcutLoadOverrides(){
  const out = {};
  try {
    if (typeof localStorage === 'undefined') return out;
    const raw = localStorage.getItem(SHORTCUT_STORE_KEY);
    if (!raw) return out;
    const parsed = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object') return out;
    SHORTCUT_DEFAULTS.forEach(d => {
      const item = parsed[d.id];
      if (item && typeof item.key === 'string' && item.key && Array.isArray(item.mods)){
        out[d.id] = { key:item.key, mods:SHORTCUT_MOD_ORDER.filter(m => item.mods.indexOf(m) >= 0) };
      }
    });
  } catch (e) { /* 存储损坏时按默认表启动，不覆盖原文件（同 src Reload 容错） */ }
  return out;
}
function shortcutSaveOverrides(){
  try {
    if (typeof localStorage === 'undefined') return;
    localStorage.setItem(SHORTCUT_STORE_KEY, JSON.stringify(SHORTCUT_OVERRIDES));
  } catch (e) { /* 落盘失败只影响下次打开，本次运行改键仍生效 */ }
}
let SHORTCUT_OVERRIDES = shortcutLoadOverrides();
/* 自检用：模拟重新打开原型后从本地记忆恢复（不改动存储键常量） */
function shortcutReload(){ SHORTCUT_OVERRIDES = shortcutLoadOverrides(); }

function shortcutDefault(id){ return SHORTCUT_DEFAULTS.find(d => d.id === id) || null; }
/* 当前生效的按键：有改键覆盖用覆盖，否则用默认 */
function shortcutResolve(id){
  const def = shortcutDefault(id);
  if (!def) return null;
  return SHORTCUT_OVERRIDES[id] || { key:def.key, mods:def.mods.slice() };
}
/* 手势文本：修饰键按 Ctrl / Shift / Alt 顺序，再接键名（= / - / 0 / 字母 / F5） */
function shortcutFormat(key, mods){
  const parts = [];
  SHORTCUT_MOD_ORDER.forEach(m => { if ((mods || []).indexOf(m) >= 0) parts.push(m); });
  parts.push(String(key));
  return parts.join('+');
}
function shortcutGestureOf(id){
  const r = shortcutResolve(id);
  return r ? shortcutFormat(r.key, r.mods) : '';
}
function shortcutIsCustomized(id){ return Object.prototype.hasOwnProperty.call(SHORTCUT_OVERRIDES, id); }
function shortcutIsFunctionKey(key){ return /^F([1-9]|1[0-9]|2[0-4])$/.test(String(key || '')); }

/* 设置改键：无修饰键的字母 / 数字 / 符号键、Esc、与其它命令重复一律拒绝并给出中文原因（同 src TrySet） */
function shortcutTrySet(id, key, mods){
  const def = shortcutDefault(id);
  if (!def) return { ok:false, error:'未登记的快捷键：' + id + '。' };
  const normalizedMods = SHORTCUT_MOD_ORDER.filter(m => (mods || []).indexOf(m) >= 0);
  if (key === 'Escape') return { ok:false, error:'Esc 是系统级取消键，不能绑定为命令快捷键。' };
  if (!normalizedMods.length && !shortcutIsFunctionKey(key)){
    return { ok:false, error:'无修饰键的字母 / 数字 / 符号键会抢占输入框，请加 Ctrl / Shift / Alt，或改用 F1–F12。' };
  }
  for (const other of SHORTCUT_DEFAULTS){
    if (other.id === id) continue;
    const r = shortcutResolve(other.id);
    if (r.key === key && r.mods.slice().sort().join('+') === normalizedMods.slice().sort().join('+')){
      return { ok:false, error:'该手势已被「' + other.label + '」占用：' + shortcutFormat(key, normalizedMods) + '。' };
    }
  }
  SHORTCUT_OVERRIDES[id] = { key, mods:normalizedMods };
  shortcutSaveOverrides();
  return { ok:true, error:null };
}
function shortcutReset(id){
  if (Object.prototype.hasOwnProperty.call(SHORTCUT_OVERRIDES, id)){
    delete SHORTCUT_OVERRIDES[id];
    shortcutSaveOverrides();
  }
}
function shortcutResetAll(){
  SHORTCUT_OVERRIDES = {};
  shortcutSaveOverrides();
}
/* 兜底检查：旧记忆文件里若有重复手势，返回冲突清单（同 src Conflicts） */
function shortcutConflicts(){
  const seen = {}, out = [];
  SHORTCUT_DEFAULTS.forEach(d => {
    const g = shortcutGestureOf(d.id);
    if (seen[g]) out.push(g + '：' + seen[g] + ' / ' + d.label);
    else seen[g] = d.label;
  });
  return out;
}
function shortcutSummaryText(){
  const total = SHORTCUT_DEFAULTS.length;
  const customized = SHORTCUT_DEFAULTS.filter(d => shortcutIsCustomized(d.id)).length;
  return customized === 0
    ? '共 ' + total + ' 条全局快捷键，全部为默认键位。'
    : '共 ' + total + ' 条全局快捷键，其中 ' + customized + ' 条已改键。';
}

/* 事件 → { key, mods }：Ctrl 与 ⌘ 都按 Ctrl 记（macOS 上 Cmd+K 等价 Ctrl+K）；单独修饰键返回 null */
function shortcutKeyOfEvent(e){
  const k = e.key;
  if (!k || k === 'Control' || k === 'Shift' || k === 'Alt' || k === 'Meta' || k === 'OS' || k === 'CapsLock') return null;
  const mods = [];
  if (e.ctrlKey || e.metaKey) mods.push('Ctrl');
  if (e.shiftKey) mods.push('Shift');
  if (e.altKey) mods.push('Alt');
  let key;
  if (k.length === 1) key = k.toUpperCase();
  else key = k;   /* F1–F24 与 ArrowUp / Delete / Home 等按原名记录 */
  return { key, mods };
}
/* 按键 → 命中的命令 Id（没有命中返回 null） */
function shortcutMatchEvent(e){
  const parsed = shortcutKeyOfEvent(e);
  if (!parsed) return null;
  for (const d of SHORTCUT_DEFAULTS){
    const r = shortcutResolve(d.id);
    if (r.key === parsed.key && r.mods.slice().sort().join('+') === parsed.mods.slice().sort().join('+')) return d.id;
  }
  return null;
}

/* 改键捕获（events.js 在 state.rebind 有值时最先调用）：
 * Esc 取消；单独按修饰键忽略并继续等待；其余组合走 TrySet，成功 / 失败都在配置中心原位提示 */
function shortcutCaptureKey(e){
  if (!state.rebind) return false;
  if (e.key === 'Escape'){
    e.preventDefault();
    state.rebind = null;
    state.shortcutStatus = '';
    render();
    toast('已取消改键（保持原快捷键）');
    return true;
  }
  const parsed = shortcutKeyOfEvent(e);
  if (!parsed) return true;   /* 只按了修饰键：继续等组合 */
  e.preventDefault();
  const target = state.rebind;
  const result = shortcutTrySet(target.id, parsed.key, parsed.mods);
  state.rebind = null;
  if (!result.ok){
    state.shortcutStatus = '⚠ ' + result.error;
    render();
    toast('改键被拒绝：' + result.error, 'warning');
    return true;
  }
  const gesture = shortcutGestureOf(target.id);
  state.shortcutStatus = '已改键：' + target.label + ' → ' + gesture + '（立即生效）。';
  render();
  toast('已改键：' + target.label + ' → ' + gesture + '（立即生效）', 'success');
  return true;
}

/* 界面缩放：+1 放大 / -1 缩小 / 0 复位（档位与 src UiZoom 一致） */
function shortcutZoom(dir){
  const cur = state.zoom || 1;
  let idx = 0;
  SHORTCUT_ZOOM_LEVELS.forEach((lv, i) => {
    if (Math.abs(lv - cur) < Math.abs(SHORTCUT_ZOOM_LEVELS[idx] - cur)) idx = i;
  });
  idx = dir === 0 ? 2 : Math.max(0, Math.min(SHORTCUT_ZOOM_LEVELS.length - 1, idx + dir));
  state.zoom = SHORTCUT_ZOOM_LEVELS[idx];
  render();
  const pct = Math.round(state.zoom * 100) + '%';
  toast(dir === 0 ? '界面缩放已复位：' + pct : '界面缩放：' + pct + (dir > 0 && idx === SHORTCUT_ZOOM_LEVELS.length - 1 ? '（已到最大档）' : '') + (dir < 0 && idx === 0 ? '（已到最小档）' : ''));
  return true;
}

/* 执行全局命令（Id 与 src MainWindow 登记表一致；行为按原型已有动作落回 state） */
function shortcutRun(id){
  switch (id){
    case 'sessions.import':
      state.dialog = 'sessions';
      render();
      toast('已打开会话管理：点「导入…」导入 pcap / pcapng / HAR / SAZ');
      return true;
    case 'sessions.export':
      doPanelAction('sess-export', { dataset:{} });
      return true;
    case 'page.refresh':
      render();
      toast('已刷新当前页「' + (PAGE_NAME[state.page] || state.page) + '」（不改序号、不丢包）');
      return true;
    case 'flow.follow':
      if (state.captureMode !== 'nic'){ toast('追踪流属于网卡通道：请切换到网卡工作台后使用', 'warning'); return true; }
      openPanel('follow');                    /* v3.23：按承载面规则以弹窗打开（长文本视图） */
      toast('已打开「追踪流」面板' + (state.detailId != null ? '：包 #' + state.detailId : '（先在列表选一条包）'));
      return true;
    case 'command.palette':
      state.cmdOpen = !state.cmdOpen;
      state.cmdQuery = ''; state.cmdIndex = 0;
      render();
      return true;
    case 'zoom.in': return shortcutZoom(1);
    case 'zoom.out': return shortcutZoom(-1);
    case 'zoom.reset': return shortcutZoom(0);
  }
  return false;
}
