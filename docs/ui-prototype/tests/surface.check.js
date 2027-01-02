/* 面板承载面自检（无框架）：node tests/surface.check.js
 * 承载面规则（规范 §26.3.1 / 原型 v3.23）：内容少 → 右侧功能坞（dock）；内容多且复杂 → 模态弹窗（dialog）。
 * 直接加载真实脚本，断言：
 *  1) 分类完整：每个面板都有 surface，PANEL_SURFACE_DIALOG 全部是有效 id，dock / dialog 计数与名单
 *  2) 分流正确：openPanel 对 dock / dialog / 不存在 / 移动端 的走向；dockPanels / channelPanels 关系
 *  3) 弹窗渲染：renderPanelDialog 复用 renderPanelBody、带关闭入口与宽弹窗类；与普通对话框互斥
 *  4) 关闭逐层：dialog-close 先关顶层对话框，再关面板弹窗；goto-panel 清空弹窗
 *  5) 入口标记：工具二级菜单给 dialog 面板加「弹窗」徽标；功能坞页签只列 dock 面板且复杂面板回落详情 */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const files = [
  'js/data/packets.js', 'js/data/capture.js', 'js/data/nic-analysis.js', 'js/data/txn-analysis.js',
  'js/data/platforms.js', 'js/core/state.js', 'js/core/ui-kit.js', 'js/core/helpers.js',
  'js/data/panel-data.js', 'js/data/protocols.js', 'js/data/tcp-seq.js',
  'js/panels/protocol-panels.js', 'js/panels/panel-renderers.js', 'js/panels/spec-panels.js',
  'js/components/workspace-chrome.js', 'js/components/dialogs.js', 'js/core/actions.js'
];

const asserts = `
function ok(cond, msg){ if (!cond) throw new Error('FAIL: ' + msg); console.log('ok  ' + msg); }
function render(){}
function toast(){}

// ── 1. 分类完整 ──
const dialogs = PANEL_DEFS.filter(d => d.surface === 'dialog');
const docks = PANEL_DEFS.filter(d => d.surface === 'dock');
ok(PANEL_DEFS.every(d => d.surface === 'dock' || d.surface === 'dialog'), '每个面板都有承载面（dock | dialog）');
ok(dialogs.length === PANEL_SURFACE_DIALOG.length, 'surface=dialog 的面板数 = PANEL_SURFACE_DIALOG 条数（' + dialogs.length + '）');
ok(new Set(PANEL_SURFACE_DIALOG).size === PANEL_SURFACE_DIALOG.length, 'PANEL_SURFACE_DIALOG 无重复 id');
ok(PANEL_SURFACE_DIALOG.every(id => !!PANEL_BY_ID[id]), 'PANEL_SURFACE_DIALOG 的每个 id 都是有效面板');
ok(PANEL_DEFS.length === 63 && dialogs.length === 29 && docks.length === 34, '63 面板 = 29 弹窗 + 34 功能坞');

/* 复杂面板（内容多且复杂）全部进弹窗：发送器 / 规则 / 比对 / 取值 / 工具箱 / 编辑封包 / 解码器 / 多页签 */
['packet','toolbox','follow','editpkt','composer','replay','nic','decoder',
 'values','compare','intercept','modifier','responder','redirect','appsend','http','scheme','forwarder',
 'webcompare','webvalues','webbreak','webrewrite','webmock','webrdr','webhttp','collection','mockserver','webforward','codegen']
  .forEach(id => ok(PANEL_BY_ID[id] && PANEL_BY_ID[id].surface === 'dialog', '弹窗：' + id + '（' + (PANEL_BY_ID[id] || {}).title + '）'));

/* 轻量面板（只读表 / 少量开关）留在右侧功能坞 */
['detail','log','protocols','endpoints','conv','resolve','expert','iograph','protodist','dedup','geo','nicca','pcap','pcapfile','lua',
 'applist','listfilter','appstats','appexpert','apptime','proxy2','webhook','mcp','api','codec','publish',
 'websess','webfilter','webws','waterfall','webstats','upstream','webca','webexport']
  .forEach(id => ok(PANEL_BY_ID[id] && PANEL_BY_ID[id].surface === 'dock', '功能坞：' + id + '（' + (PANEL_BY_ID[id] || {}).title + '）'));

// ── 2. 分流 ──
state.captureMode = 'nic'; state.platform = 'windows';
state.dockPanel = 'detail'; state.panelDialog = null; state.dockOpen = false; state.menuGroup = 'send';

ok(openPanel('protocols') === true, 'openPanel(protocols) 返回 true');
ok(state.dockPanel === 'protocols' && state.panelDialog === null && state.dockOpen === true && state.menuGroup === null,
  '轻量面板 → 右侧功能坞（dockPanel=protocols，展开，收起二级菜单）');

ok(openPanel('composer') === true, 'openPanel(composer) 返回 true');
ok(state.panelDialog === 'composer', '复杂面板 → 弹窗（panelDialog=composer）');
ok(state.dockPanel === 'protocols', '弹窗打开不改变功能坞当前面板（dockPanel 仍为 protocols）');

ok(openPanel('no-such-panel') === false && state.panelDialog === 'composer', '不存在的面板 id：openPanel 返回 false 且不改状态');
ok(openPanel('http') === false, '跨通道不可见面板（网卡通道下的 app 面板 http）：拒绝打开');

/* 应用通道：dialog 面板可打开 */
state.captureMode = 'app';
ok(openPanel('http') === true && state.panelDialog === 'http', '应用通道 openPanel(http) → 弹窗');

/* 移动端：没有右侧功能坞 / 面板弹窗，一律走全屏 Sheet（mobilePanel） */
state.captureMode = 'nic'; state.panelDialog = null; state.dockPanel = 'detail';
state.platform = 'android';
ok(openPanel('composer') === true && state.panelDialog === null && state.dockPanel === 'composer',
  '移动端 openPanel(composer) 不设 panelDialog（全屏 Sheet 承载）');
state.platform = 'windows';

/* dockPanels = 当前通道可见的轻量面板；channelPanels 仍为全部可见面板 */
state.captureMode = 'nic';
const dp = dockPanels();
ok(dp.length === 15 && dp.every(d => d.surface === 'dock' && d.ch === 'nic' || d.ch === 'all'), '网卡通道功能坞页签面板 15 个（' + dp.map(d => d.id).join(',') + '）');
ok(channelPanels().length === 23 && channelPanels().every(d => dp.indexOf(d) >= 0 || d.surface === 'dialog'), 'channelPanels 23 = 15 轻量 + 8 弹窗（网卡通道：共用 4 + 网卡 19）');
ok(dp.every(d => PANEL_SURFACE_DIALOG.indexOf(d.id) < 0), 'dockPanels 不含任何 dialog 面板');
state.captureMode = 'app';
ok(dockPanels().length === 13 && dockPanels().every(d => d.surface === 'dock'), '应用通道功能坞页签 13 个（应用 21 面板中 11 轻量 + 共用 2）');
state.captureMode = 'web';
ok(dockPanels().length === 10 && dockPanels().every(d => d.surface === 'dock'), 'Web 通道功能坞页签 10 个');
state.captureMode = 'nic';

// ── 3. 弹窗渲染 ──
state.panelDialog = 'composer'; state.dialog = null;
const body = renderPanelBody('composer');
const h = renderPanelDialog();
ok(h.indexOf('class="dlg panel-dlg"') > 0 && h.indexOf('复杂面板 · 弹窗') > 0, 'renderPanelDialog：宽弹窗类 panel-dlg + 「复杂面板 · 弹窗」标');
ok(h.indexOf('data-act="dialog-close"') > 0 && h.indexOf('aria-modal="true"') > 0, '面板弹窗带关闭入口与模态语义');
ok(h.indexOf('data-scroll="paneldlg"') > 0, '弹窗主体带滚动记忆锚点 data-scroll="paneldlg"');
ok(h.indexOf(body) >= 0 && body.indexOf('data-field="sender.scheme"') >= 0, '弹窗内容 = renderPanelBody(composer)（复用面板渲染，无第二套内容）');
ok(h.indexOf('data-act="sender-start"') > 0, '面板体内动作在弹窗内照常可用（sender-start）');

const all1 = renderDialogs();
ok(all1.indexOf('panel-dlg') > 0, '无普通对话框时 renderDialogs 渲染面板弹窗');
state.dialog = 'capture';
const all2 = renderDialogs();
ok(all2.indexOf('捕获配置') > 0 && all2.indexOf('panel-dlg') < 0, '普通对话框打开时占用模态位（与面板弹窗互斥，只渲染最上层）');
state.dialog = null;
ok(renderDialogs().indexOf('panel-dlg') > 0, '关掉普通对话框后回到面板弹窗');
state.panelDialog = 'no-such';
ok(renderPanelDialog() === '' && renderDialogs() === '', '无效 panelDialog 不渲染（无空白弹窗 / 无残留遮罩）');

// ── 4. 关闭逐层 + 统一入口 ──
state.panelDialog = 'composer'; state.dialog = 'capture'; state.rebind = null;
doPanelAction('dialog-close', { dataset:{} });
ok(state.dialog === null && state.panelDialog === 'composer', 'dialog-close 第一层：只关顶层普通对话框');
doPanelAction('dialog-close', { dataset:{} });
ok(state.panelDialog === null, 'dialog-close 第二层：再关面板弹窗');
doPanelAction('dialog-close', { dataset:{} });
ok(state.panelDialog === null && state.dialog === null, '没有浮层时 dialog-close 无副作用');

state.captureMode = 'app'; state.dockPanel = 'applist'; state.panelDialog = null;
doPanelAction('panel', { dataset:{ value:'http' } });
ok(state.panelDialog === 'http' && state.dockPanel === 'applist', '动作 panel（应用通道）选 http → 弹窗，不改功能坞');
doPanelAction('panel', { dataset:{ value:'log' } });
ok(state.panelDialog === null && state.dockPanel === 'log', '动作 panel 选 log（轻量）→ 右侧功能坞，清掉弹窗');

state.captureMode = 'nic'; state.panelDialog = 'composer';
doPanelAction('goto-panel', { dataset:{ value:'protocols' } });
ok(state.panelDialog === null && state.dockPanel === 'protocols' && state.dockOpen === true, 'goto-panel 先清弹窗再按承载面打开（protocols → 功能坞）');
state.panelDialog = 'webrewrite'; state.captureMode = 'web';
doPanelAction('goto-panel', { dataset:{ value:'webhttp' } });
ok(state.panelDialog === 'webhttp', 'goto-panel 指向复杂面板（webhttp）→ 弹窗');

// ── 5. 入口标记与功能坞页签 ──
state.captureMode = 'nic'; state.panelDialog = null; state.dockPanel = 'detail'; state.menuGroup = 'modify';
const menuNic = renderToolMenus();
const nicModifyDlg = PANEL_DEFS.filter(d => d.group === 'modify' && (d.ch === 'all' || d.ch === 'nic') && d.surface === 'dialog').length;
ok((menuNic.match(/class="pm-tag"/g) || []).length === nicModifyDlg, '网卡「改写」菜单的弹窗徽标数 = 该组弹窗面板数（' + nicModifyDlg + '）');
ok(menuNic.indexOf('data-value="editpkt"') > 0 && menuNic.indexOf('数据包') < 0, '网卡改写菜单含 editpkt');
ok(/data-value="editpkt"[^>]*>[\\s\\S]*?pm-tag/.test(menuNic), 'editpkt 菜单项带「弹窗」徽标');
state.captureMode = 'app'; state.menuGroup = 'modify';
const menuApp = renderToolMenus();
ok((menuApp.match(/class="pm-tag"/g) || []).length === 4, '应用「改写」菜单 4 个面板（拦截/修改/回复/重定向）都标弹窗');
state.menuGroup = 'classify';
const menuClassify = renderToolMenus();
ok((menuClassify.match(/class="pm-tag"/g) || []).length === 1, '应用「分类管理」只有 packet（封包五页签）1 个弹窗徽标');
ok(/data-value="applist"[^>]*>[\\s\\S]*?<\\/button>/.test(menuClassify) && !/data-value="applist"[^>]*>[\\s\\S]*?pm-tag/.test(menuClassify.split('data-value="applist"')[1].split('</button>')[0]),
  '轻量项 applist 不带弹窗徽标');

state.captureMode = 'nic'; state.dockPanel = 'protocols'; state.panelDialog = null;
const dockHtml = renderDock(true);
ok((dockHtml.match(/class="dt /g) || []).length === dp.length, '功能坞页签数 = dockPanels 数（' + dp.length + '）');
ok(dockHtml.indexOf('data-value="protocols"') > 0, '功能坞页签含当前轻量面板 protocols');
/* v3.26：面板底部「相关面板」快捷入口可指向复杂面板（点击按承载面分流打开弹窗），
 * 页签本身仍只列轻量面板——只对页签行断言 */
const dockTabsHtml = dockHtml.slice(0, dockHtml.indexOf('class="dock-head"'));
ok(PANEL_SURFACE_DIALOG.every(id => dockTabsHtml.indexOf('data-value="' + id + '"') < 0), '功能坞页签不含任何复杂面板 id');
/* 残留的 dockPanel 指向复杂面板时回落详情，不把复杂面板塞进 256px 功能坞 */
state.dockPanel = 'composer';
const dockFallback = renderDock(true);
ok(dockFallback.indexOf('data-value="detail"') > 0 && (dockFallback.match(/class="dt on"/g) || []).length === 1, 'dockPanel 指向复杂面板时落回详情（detail 页签高亮）');
ok(dockFallback.indexOf('sender-scheme') < 0, '复杂面板内容不会渲染在右侧功能坞里');

console.log('\\n面板承载面自检通过');
`;

const src = 'let mulberry32 = () => () => 0.5;\n'
  + 'var window = { innerWidth:1440, innerHeight:900 };\n'
  + 'var localStorage = (function(){ var s = {}; return { getItem:function(k){ return Object.prototype.hasOwnProperty.call(s,k) ? s[k] : null; }, setItem:function(k,v){ s[k] = String(v); }, removeItem:function(k){ delete s[k]; } }; })();\n'
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n')
  + asserts;
eval(src);   /* eslint-disable-line no-eval */
