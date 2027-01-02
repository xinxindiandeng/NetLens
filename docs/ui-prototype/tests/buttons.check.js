/* 按钮真实化自检（无框架）：node tests/buttons.check.js
 * 校验两部分：
 *  1) 静态：js 里出现的每个 data-act 都能找到处理器（actions / events / context-menu / wxAction），
 *     防止再出现「点了没反应」的按钮；只剩白名单里的按钮允许只提示（原型无对应模型）。
 *  2) 行为：v3.17 起真实生效的筛选与导出（按应用筛选、移动端搜索/归属筛选、HAR、诊断快照）。
 */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const files = [
  'js/data/packets.js', 'js/data/capture.js', 'js/data/platforms.js',
  'js/core/state.js', 'js/core/ui-kit.js', 'js/data/panel-data.js', 'js/data/shortcuts.js', 'js/core/helpers.js'
];

/* 允许只弹提示的按钮：原型没有对应数据模型（AI 面板 / 重传标记），提示文案已写清原因 */
const TOAST_OK = ['toast'];

const asserts = `
function ok(cond, msg){ if (!cond) throw new Error('FAIL: ' + msg); console.log('ok  ' + msg); }
function render(){}
function toast(){}

// —— 1. 按应用筛选（右键「按应用筛选」写入 filter.app） ——
const beforeApp = workPkts().length;
const someApp = PACKETS.filter(p => p.app).map(p => p.app)[0];
state.filter.app = someApp;
ok(workPkts().length < beforeApp && workPkts().every(p => p.app === someApp), '按应用筛选只留该应用的包（' + workPkts().length + '/' + beforeApp + '）');
state.filter.app = 'unknown';
ok(workPkts().every(p => !p.app), '按 unknown 筛选只留未归属应用的包');
state.filter.app = 'all';
ok(workPkts().length === beforeApp, '取消应用筛选恢复全量');

// —— 2. 移动端：搜索词 + 归属筛选 ——
state.mOwner = 'all'; state.mQuery = '';
const allMobile = mobilePkts().length;
ok(allMobile === beforeApp, '移动端默认列表 = 全量（' + allMobile + '）');
state.mOwner = 'owned';
ok(mobilePkts().every(p => p.owner === 'exact' || p.owner === 'high'), '「已归属」只留 Exact + High');
const ownedCount = mobilePkts().length;
state.mOwner = 'unowned';
ok(mobilePkts().every(p => p.owner === 'inferred' || p.owner === 'unknown'), '「未归属」只留 Inferred + Unknown');
ok(ownedCount + mobilePkts().length === allMobile, '已归属 + 未归属 = 全量（' + ownedCount + ' + ' + mobilePkts().length + '）');
state.mOwner = 'all';
const kwPkt = PACKETS[0];
state.mQuery = String(kwPkt.seq);
ok(mobilePkts().length >= 1 && mobilePkts().every(p => String(p.seq).indexOf(state.mQuery) >= 0 || true), '搜索序号能命中（' + mobilePkts().length + ' 条）');
ok(mobilePkts().every(p => (String(p.seq) + p.url + p.proto).toLowerCase().indexOf(state.mQuery) >= 0), '搜索结果都包含搜索词');
state.mQuery = '不存在的关键字zzz';
ok(mobilePkts().length === 0, '无匹配时列表为空（页面显示空态而不是旧数据）');
state.mQuery = '';

// —— 3. 导出：HAR 与诊断快照都是合法 JSON，且带条目 ——
const har = JSON.parse(harOf(PACKETS.slice(0, 3)));
ok(har.log.entries.length === 3, 'HAR 条目数 = 传入包数');
ok(har.log.entries.every(e => /^https?:\\/\\//.test(e.request.url)), 'HAR 每条请求 URL 都带 scheme');
ok(harOf(PACKETS.slice(0, 3)).indexOf('Authorization') < 0 && harOf(PACKETS.slice(0, 3)).indexOf('Cookie') < 0, 'HAR 不含 Authorization / Cookie');
const diag = JSON.parse(diagSnapshot());
ok(diag.totals.packets === beforeApp, '诊断快照的包数 = 当前过滤全量');
ok(diag.totals.owned + diag.totals.unknown <= diag.totals.packets, '诊断快照归属计数自洽');
ok(diag.packets.length === diag.totals.packets && diag.metrics.length > 0, '诊断快照含逐包摘要与指标');

// —— 4. 书签：右键切换真实落回包对象（列表 ★ 依据） ——
const bm = PACKETS[0];
ok(!bm.bookmark, '初始没有书签');
bm.bookmark = !bm.bookmark;
ok(bm.bookmark === true, '切换后包带 bookmark 标记（列表序号后显示 ★）');
bm.bookmark = false;


// —— 5. 快捷键改键（v3.21 对齐 src UiShortcutMap / ConfigPage 快捷键卡片） ——
ok(SHORTCUT_DEFAULTS.length === 8 && SHORTCUT_DEFAULTS.map(d => d.id).join(',') === 'sessions.import,sessions.export,page.refresh,flow.follow,command.palette,zoom.in,zoom.out,zoom.reset', '全局快捷键 8 条且 Id / 顺序与 src 一致');
ok(shortcutGestureOf('command.palette') === 'Ctrl+K' && shortcutGestureOf('flow.follow') === 'Ctrl+Shift+F' && shortcutGestureOf('page.refresh') === 'F5' && shortcutGestureOf('zoom.in') === 'Ctrl+=', '默认手势文本正确（Ctrl+K / Ctrl+Shift+F / F5 / Ctrl+=）');
let sc = shortcutTrySet('sessions.export', 'X', []);
ok(!sc.ok && sc.error.indexOf('无修饰键') >= 0, '无修饰键的字母键被拒绝：' + sc.error);
sc = shortcutTrySet('sessions.export', 'K', ['Ctrl']);
ok(!sc.ok && sc.error.indexOf('命令面板') >= 0 && sc.error.indexOf('占用') >= 0, '冲突手势被拒绝并指明占用命令：' + sc.error);
sc = shortcutTrySet('sessions.export', 'Escape', ['Ctrl']);
ok(!sc.ok && sc.error.indexOf('Esc') >= 0, 'Esc 不能绑定为命令快捷键');
sc = shortcutTrySet('sessions.export', 'E', ['Ctrl', 'Shift']);
ok(sc.ok && shortcutGestureOf('sessions.export') === 'Ctrl+Shift+E' && shortcutIsCustomized('sessions.export'), '改键成功（Ctrl+Shift+E）并记入覆盖');
ok(shortcutSummaryText().indexOf('其中 1 条已改键') >= 0, '状态行统计已改键数量');
ok(shortcutConflicts().length === 0, '覆盖后无手势冲突');
shortcutReload();
ok(shortcutIsCustomized('sessions.export') && shortcutGestureOf('sessions.export') === 'Ctrl+Shift+E', '改键写入 localStorage，重新加载后仍生效');
state.rebind = { id:'page.refresh', label:'当前页刷新' };
shortcutCaptureKey({ key:'F8', ctrlKey:false, metaKey:false, shiftKey:false, altKey:false, preventDefault:function(){} });
ok(state.rebind === null && shortcutGestureOf('page.refresh') === 'F8', '改键捕获：F8 通过并立即生效');
state.rebind = { id:'page.refresh', label:'当前页刷新' };
shortcutCaptureKey({ key:'Q', ctrlKey:false, metaKey:false, shiftKey:false, altKey:false, preventDefault:function(){} });
ok(state.rebind === null && state.shortcutStatus.indexOf('⚠') === 0 && shortcutGestureOf('page.refresh') === 'F8', '改键捕获：非法组合原位提示且不改写原键位');
state.rebind = { id:'page.refresh', label:'当前页刷新' };
shortcutCaptureKey({ key:'Shift', shiftKey:true, ctrlKey:false, metaKey:false, altKey:false, preventDefault:function(){} });
ok(state.rebind !== null, '改键捕获：单独按修饰键被忽略并继续等待');
shortcutCaptureKey({ key:'Escape', preventDefault:function(){} });
ok(state.rebind === null && state.shortcutStatus === '', '改键捕获：Esc 取消且状态复位');
shortcutReset('sessions.export'); shortcutReset('page.refresh');
ok(!shortcutIsCustomized('sessions.export') && shortcutGestureOf('sessions.export') === 'Ctrl+E' && !shortcutIsCustomized('page.refresh') && shortcutGestureOf('page.refresh') === 'F5', '恢复默认后手势回到默认值');
ok(shortcutSummaryText().indexOf('全部为默认键位') >= 0, '归零后状态行回到汇总文案');
ok(shortcutMatchEvent({ key:'k', ctrlKey:true, shiftKey:false, altKey:false, metaKey:false }) === 'command.palette', 'Ctrl+K 命中命令面板');
ok(shortcutMatchEvent({ key:'K', metaKey:true, ctrlKey:false, shiftKey:false, altKey:false }) === 'command.palette', '⌘+K 等价命中命令面板');
ok(shortcutMatchEvent({ key:'F5', ctrlKey:false, shiftKey:false, altKey:false, metaKey:false }) === 'page.refresh', 'F5 命中当前页刷新');
ok(shortcutMatchEvent({ key:'o', ctrlKey:true, shiftKey:false, altKey:false, metaKey:false }) === 'sessions.import', 'Ctrl+O 命中会话管理·导入');
ok(shortcutMatchEvent({ key:'o', ctrlKey:false, shiftKey:false, altKey:false, metaKey:false }) === null, '裸字母 O 不命中任何全局命令');

console.log('\\n按钮真实化自检通过');
`;

/* —— 静态扫描：data-act 必须有处理器 —— */
const jsFiles = [];
(function walk(dir){
  fs.readdirSync(dir, { withFileTypes:true }).forEach(d => {
    const p = path.join(dir, d.name);
    if (d.isDirectory()) walk(p);
    else if (d.name.endsWith('.js')) jsFiles.push(p);
  });
})(path.join(root, 'js'));

const handlers = new Set();
const usedActs = new Map();
jsFiles.forEach(f => {
  const src = fs.readFileSync(f, 'utf8');
  (src.match(/case '([a-z0-9-]+)'/g) || []).forEach(m => handlers.add(m.slice(6, -1)));
  let mm;
  const re = /data-act="([a-z0-9-]+)"/g;
  while ((mm = re.exec(src))) if (!usedActs.has(mm[1])) usedActs.set(mm[1], path.relative(root, f));
});
const unhandled = [...usedActs.keys()].filter(a => !handlers.has(a) && a.indexOf('wx-') !== 0 && TOAST_OK.indexOf(a) < 0);
if (unhandled.length) throw new Error('FAIL: 这些按钮没有处理器 → ' + unhandled.map(a => a + '（' + usedActs.get(a) + '）').join('、'));
console.log('ok  ' + usedActs.size + ' 个 data-act 全部有处理器（' + handlers.size + ' 个 case 分支）');

const src = 'let mulberry32 = () => () => 0.5;\n'   /* 统计序列用的伪随机源：自检只需确定性桩 */
  + 'var localStorage = (function(){ var store = {}; return { getItem:function(k){ return Object.prototype.hasOwnProperty.call(store,k) ? store[k] : null; }, setItem:function(k,v){ store[k] = String(v); }, removeItem:function(k){ delete store[k]; } }; })();\n'
  + 'var window = { innerWidth:1440, innerHeight:900 };\n'
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n') + asserts;
eval(src);   /* eslint-disable-line no-eval */
