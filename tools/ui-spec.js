#!/usr/bin/env node
// NetLens UI 描述层（docs/ui-spec）生成与校验 —— 零依赖 Node 脚本。
//
// 为什么有这条脚本：
//   docs/ui-prototype 是「UI 演示层」：HTML/CSS/JS 在浏览器里模拟抓包与交互，mock 数据、全局 state、
//   setTimeout、localStorage、PACKETS.push 都只服务于演示。直接把原型 JS 当实现依据会误判。
//   docs/ui-spec 是「描述层」：把原型里可枚举的事实（页面 / 面板 / data-act / data-field / 对话框）
//   抽成模型易读的清单与字典，并写清「原型模拟 → 客户端实现」的落点。
//
// 用法：
//   node tools/ui-spec.js            重新生成 docs/ui-spec/{manifest.json,panels.md,actions.md,fields.md}
//   node tools/ui-spec.js --check    只校验不写文件：生成物一致 + 原型 banner + 描述层锚点完整
'use strict';

const fs = require('fs');
const path = require('path');

const ROOT = path.resolve(__dirname, '..');
const PROTO_REL = 'docs/ui-prototype';
const SPEC_REL = 'docs/ui-spec';
const PROTO = path.join(ROOT, PROTO_REL);
const SPEC = path.join(ROOT, SPEC_REL);
const CHECK = process.argv.includes('--check');

const GEN_FILES = ['manifest.json', 'panels.md', 'actions.md', 'fields.md'];
const JS_BANNER_MARK = '原型模拟层 · 非规范';
const CSS_BANNER_MARK = '原型样式 · 仅演示';

const errors = [];
const fail = msg => errors.push(msg);
const readText = p => fs.readFileSync(p, 'utf8');
const toPosix = p => p.split(path.sep).join('/');
const relProto = p => toPosix(path.relative(PROTO, p));
const cell = v => String(v == null ? '' : v).replace(/\|/g, '\\|').replace(/\r?\n/g, ' ');

function walk(dir, out) {
  out = out || [];
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) {
      if (e.name === 'node_modules' || e.name === '.git') continue;
      walk(p, out);
    } else out.push(p);
  }
  return out;
}

/* ─────────────────────────── 1. 原型事实抽取 ─────────────────────────── */

const protoAllAbs = walk(PROTO).filter(p => !toPosix(p).includes('/tests/'));   // 自检脚本不属于 UI 演示源码
const protoJs = protoAllAbs.filter(p => p.endsWith('.js'));
const protoCss = protoAllAbs.filter(p => p.endsWith('.css'));
const protoHtmlPath = path.join(PROTO, 'netlens-ui-platforms.html');
const protoHtml = readText(protoHtmlPath);
const protoVersion = (protoHtml.match(/<title>[^<]*?v(\d+\.\d+)<\/title>/) || [])[1] || '?';

const scanFiles = protoJs.concat([protoHtmlPath]);

// —— data-act / data-field / data-dialog ——
const actUsedIn = new Map();      // act -> Set(rel)
const fieldUsedIn = new Map();    // field -> Set(rel)
const dialogLiteral = new Set();

for (const f of scanFiles) {
  const src = readText(f);
  const rel = relProto(f);
  for (const m of src.matchAll(/data-act="([a-z0-9-]+)"/g)) {
    if (!actUsedIn.has(m[1])) actUsedIn.set(m[1], new Set());
    actUsedIn.get(m[1]).add(rel);
  }
  /* v3.25：dpItem(on, '<act>', value, title, sub) 的第二个参数是 data-act（由 helpers.js 拼进按钮，字面量扫描看不到） */
  for (const m of src.matchAll(/dpItem\([^,\n]+,\s*'([a-z0-9-]+)'/g)) {
    if (!actUsedIn.has(m[1])) actUsedIn.set(m[1], new Set());
    actUsedIn.get(m[1]).add(rel);
  }
  for (const m of src.matchAll(/data-field="([A-Za-z0-9_.]+)"/g)) {
    if (!fieldUsedIn.has(m[1])) fieldUsedIn.set(m[1], new Set());
    fieldUsedIn.get(m[1]).add(rel);
  }
  for (const m of src.matchAll(/data-dialog="([a-z-]+)"/g)) dialogLiteral.add(m[1]);
}

// 动态拼出来的字段（cap.<k> / services.<k>）按原型实际键集展开
const listFields = [...fieldUsedIn.keys()];
for (const f of scanFiles) {
  const src = readText(f);
  const rel = relProto(f);
  if (/data-field="cap\.' \+ k \+ '"/.test(src)) {
    for (const k of ['tcp', 'udp', 'http', 'https', 'ws']) addField('cap.' + k, rel);
  }
  if (/data-field="services\.' \+ k \+ '"/.test(src)) {
    const svcBlock = (readText(path.join(PROTO, 'js/core/state.js')).match(/services:\{([^}]+)\}/) || [])[1] || '';
    for (const k of svcBlock.split(',').map(s => s.split(':')[0].trim()).filter(Boolean)) addField('services.' + k, rel);
  }
}
function addField(name, rel) {
  if (!fieldUsedIn.has(name)) fieldUsedIn.set(name, new Set());
  fieldUsedIn.get(name).add(rel);
}

// —— data-act 处理器（case 分支，wx-* 走 wxAction 同属 case） ——
const actHandledIn = new Map();
for (const f of protoJs) {
  const src = readText(f);
  const rel = relProto(f);
  for (const m of src.matchAll(/case '([a-z0-9-]+)'/g)) {
    if (!actHandledIn.has(m[1])) actHandledIn.set(m[1], new Set());
    actHandledIn.get(m[1]).add(rel);
  }
}
for (const act of actUsedIn.keys()) {
  if (!actHandledIn.has(act)) fail(`原型动作 ${act} 没有处理器（case 分支），先在原型里接线`);
}

// —— PANEL_DEFS 面板目录 ——
const panelDataSrc = readText(path.join(PROTO, 'js/data/panel-data.js'));
const panelBlockStart = panelDataSrc.indexOf('const PANEL_DEFS = [');
const panelBlock = panelBlockStart < 0 ? '' : panelDataSrc.slice(panelBlockStart, panelDataSrc.indexOf('\n];', panelBlockStart));
const panels = [];
for (const m of panelBlock.matchAll(/\{\s*id:'([a-z0-9-]+)',\s*title:'([^']+)',\s*icon:'([^']+)',\s*group:'([a-z]+)',\s*ch:'([a-z]+)'(?:,\s*mobile:(true|false))?(?:,\s*body:'([a-z0-9-]+)')?\s*\}/g)) {
  panels.push({ id: m[1], title: m[2], icon: m[3], group: m[4], channel: m[5], mobile: m[6] === 'true', body: m[7] || null });
}
if (!panels.length) fail('未从 js/data/panel-data.js 解析到 PANEL_DEFS');

// —— 面板承载面（v3.23 / 规范 §26.3.1）：dock = 右侧功能坞；dialog = 模态弹窗 ——
const dialogBlock = (panelDataSrc.match(/const PANEL_SURFACE_DIALOG = \[([\s\S]*?)\];/) || [])[1] || '';
const dialogPanelIds = new Set([...dialogBlock.matchAll(/'([a-z0-9-]+)'/g)].map(m => m[1]));
if (!dialogPanelIds.size) fail('未从 js/data/panel-data.js 解析到 PANEL_SURFACE_DIALOG（面板承载面名单）');
for (const id of dialogPanelIds) {
  if (!panels.some(p => p.id === id)) fail(`PANEL_SURFACE_DIALOG 中的 ${id} 不是有效面板 id`);
}
for (const p of panels) p.surface = dialogPanelIds.has(p.id) ? 'dialog' : 'dock';
const SURFACE_LABEL = { dock: '功能坞（dock）', dialog: '弹窗（dialog）' };

const groupBlock = panelDataSrc.slice(panelDataSrc.indexOf('const PANEL_GROUPS = ['), panelDataSrc.indexOf('];', panelDataSrc.indexOf('const PANEL_GROUPS = [')));
const panelGroups = [...groupBlock.matchAll(/\[\s*'([a-z]+)',\s*'([^']+)'\s*\]/g)].map(m => ({ key: m[1], label: m[2] }));

// —— FIELD_ROOTS 表单根 ——
const rootsSrc = panelDataSrc.slice(panelDataSrc.indexOf('const FIELD_ROOTS = {'), panelDataSrc.indexOf('};', panelDataSrc.indexOf('const FIELD_ROOTS = {')));
const fieldRoots = {};
for (const m of rootsSrc.matchAll(/([A-Za-z]+)\s*:\s*([A-Za-z_.]+)/g)) fieldRoots[m[1]] = m[2];
fieldRoots.wx = 'WX_FORM';   // js/data/wechat.js 运行时挂到 FIELD_ROOTS.wx

/* ─────────────────────────── 2. 描述层人工配置 ─────────────────────────── */

const AUTHORITY = [
  { rank: 1, path: 'docs/UI设计与交互规范-v3.8.md', role: '规范正文：交互规则 / 事件码 / 验收条款（唯一规范）' },
  { rank: 2, path: 'docs/ui-spec/', role: '实现契约：页面 / 面板 / 动作 / 字段 / 反误判清单（本目录，实现前先读）' },
  { rank: 3, path: 'src/NetLens.UI/', role: '现状实现：Avalonia 客户端控件树与 ViewModel（与规范冲突时按规范改代码）' },
  { rank: 4, path: 'docs/ui-prototype/', role: 'UI 演示：只看视觉与交互，mock 模拟逻辑禁止照搬' }
];

const SCREENS = [
  { id: 'SCR-WORKSPACE', page: 'workspace', title: '抓包工作台（网卡通道）', channel: 'nic', desktop: true, route: 'netlens-ui-platforms.html?platform=windows&page=workspace', anchor: 'scr-workspace', src: ['src/NetLens.UI/CapturePage.cs', 'src/NetLens.UI/PanelWorkbenchPage.cs'], spec: '§26.2 / §28.1 / §29.2 / §29.6' },
  { id: 'SCR-APPS', page: 'apps', title: '应用抓包（应用通道）', channel: 'app', desktop: true, route: 'netlens-ui-platforms.html?platform=windows&page=apps', anchor: 'scr-apps', src: ['src/NetLens.UI/TxnWorkbenchPage.cs', 'src/NetLens.UI/AppPickerDialog.cs'], spec: '§26.2 / §28.1 / §29.2 / §29.6' },
  { id: 'SCR-WEB', page: 'web', title: 'Web 抓包（Web 通道）', channel: 'web', desktop: true, route: 'netlens-ui-platforms.html?platform=windows&page=web', anchor: 'scr-web', src: ['src/NetLens.UI/TxnWorkbenchPage.cs'], spec: '§26.2 / §29.2 / §29.6' },
  { id: 'SCR-DIAG', page: 'diag', title: '归属诊断', channel: null, desktop: true, route: 'netlens-ui-platforms.html?platform=windows&page=diag', anchor: 'scr-diag', src: ['src/NetLens.UI/DiagPage.cs'], spec: '§23.1 / §26.2' },
  { id: 'SCR-WECHAT', page: 'wechat', title: '微信与小程序工作台', channel: null, desktop: true, route: 'netlens-ui-platforms.html?platform=windows&page=wechat', anchor: 'scr-wechat', src: ['src/NetLens.UI/WeChatPage.cs'], spec: '§32' },
  { id: 'SCR-MOBILE', page: 'workspace|apps|diag|tools|wechat', title: '移动端外壳（Android / iOS / 鸿蒙）', channel: null, desktop: false, route: 'netlens-ui-platforms.html?platform=android', anchor: 'scr-mobile', src: [], spec: '§23.1（形态 A–E）/ §23.5 / §29.7' }
];

const DIALOGS = [
  { id: 'DLG-CAPTURE', dialog: 'capture', title: '捕获配置', anchor: 'dlg-capture', src: ['src/NetLens.UI/ConfigPage.cs'], spec: '§27.3' },
  { id: 'DLG-PROXY', dialog: 'proxy', title: '代理服务器配置', anchor: 'dlg-proxy', src: ['src/NetLens.UI/ConfigPage.cs'], spec: '§27.3 / §29.6' },
  { id: 'DLG-UPSTREAM', dialog: 'upstream', title: '二级代理', anchor: 'dlg-upstream', src: ['src/NetLens.UI/ConfigPage.cs'], spec: '§27.3' },
  { id: 'DLG-NIC', dialog: 'nic', title: '网卡与捕获过滤器', anchor: 'dlg-nic', src: ['src/NetLens.UI/ConfigPage.cs', 'src/NetLens.UI/CapturePage.cs'], spec: '§28.1' },
  { id: 'DLG-PROCS', dialog: 'procs', title: '系统进程', anchor: 'dlg-procs', src: ['src/NetLens.UI/AppPickerDialog.cs'], spec: '§28.1 / §26.4.2' },
  { id: 'DLG-SESSIONS', dialog: 'sessions', title: '会话管理', anchor: 'dlg-sessions', src: ['src/NetLens.UI/LibraryPage.cs', 'src/NetLens.UI/MainWindow.cs'], spec: '§27.2' },
  { id: 'DLG-CONFIG', dialog: 'config', title: '配置中心', anchor: 'dlg-config', src: ['src/NetLens.UI/ConfigPage.cs'], spec: '§27.3' },
  { id: 'DLG-HTTP-RESPONSE', dialog: 'http-response', title: '发送器 · 响应查看', anchor: 'dlg-http-response', src: ['src/NetLens.UI/ComposerPanel.cs'], spec: '§26.4.6' },
  { id: 'DLG-ABOUT', dialog: 'about', title: '关于 NetLens', anchor: 'dlg-about', src: ['src/NetLens.UI/MainWindow.cs'], spec: '§26.4.18' }
];

// 原型面板 id → 客户端落点（WorkspacePanelCatalog 已注册的 23 个面板 + 独立窗口；未映射 = 仅原型演示）
const PANEL_SRC = {
  detail: { panel: 'detail', file: 'PanelWorkbenchPage.cs' },
  packet: { panel: 'packet', file: 'PanelWorkbenchPage.cs' },
  intercept: { panel: 'intercept', file: 'RuleShellPanel.cs' },
  modifier: { panel: 'modifier', file: 'RuleShellPanel.cs' },
  responder: { panel: 'responder', file: 'RuleShellPanel.cs' },
  redirect: { panel: 'redirect', file: 'RuleShellPanel.cs' },
  composer: { panel: 'composer', file: 'ComposerPanel.cs' },
  http: { panel: 'http-composer', file: 'ComposerPanel.cs', note: '同「HTTP 发送器」，参数配方见 §26.4.6' },
  appsend: { panel: 'composer', file: 'ComposerPanel.cs', note: 'body 别名 → composer' },
  values: { panel: 'values', file: 'ValuesPanel.cs' },
  webvalues: { panel: 'values', file: 'ValuesPanel.cs', note: 'body 别名 → values' },
  compare: { panel: 'compare', file: 'ComparePanel.cs' },
  webcompare: { panel: 'compare', file: 'ComparePanel.cs', note: 'body 别名 → compare' },
  decoder: { panel: 'decoder', file: 'DecoderPanel.cs' },
  toolbox: { panel: 'toolbox', file: 'ToolboxPage.cs' },
  log: { panel: 'log', file: 'LogPanel.cs' },
  api: { panel: 'api', file: 'ApiPanel.cs' },
  webhook: { panel: 'webhook', file: 'WebHookPanel.cs' },
  forwarder: { panel: 'forwarder', file: 'ForwarderPanel.cs' },
  webforward: { panel: 'forwarder', file: 'ForwarderPanel.cs', note: 'body 别名 → forwarder' },
  mcp: { panel: 'mcp', file: 'McpPanel.cs' },
  webbreak: { panel: 'intercept', file: 'RuleShellPanel.cs', note: 'body 别名 → intercept' },
  webrewrite: { panel: 'modifier', file: 'RuleShellPanel.cs', note: 'body 别名 → modifier' },
  webmock: { panel: 'responder', file: 'RuleShellPanel.cs', note: 'body 别名 → responder' },
  webrdr: { panel: 'redirect', file: 'RuleShellPanel.cs', note: 'body 别名 → redirect' },
  webhttp: { panel: 'http-composer', file: 'ComposerPanel.cs', note: 'body 别名 → http' },
  follow: { panel: null, file: 'FollowStreamWindow.cs', note: '独立窗口，不是工作台注册面板' },
  editpkt: { panel: null, file: 'PacketModifyDialog.cs', note: '改包对话框；注册面板以 WorkspacePanelCatalog 为准' },
  nicca: { panel: null, file: 'TlsCertificateChainWindow.cs', note: '证书链窗口（演示映射）' }
};

// 客户端已注册但原型没有同名面板的：在 panels.md 末尾说明，避免「原型没有 = 不用实现」
const SRC_ONLY_PANELS = [
  { panel: 'stats', title: '流量统计', file: 'PanelWorkbenchPage.cs', note: '原型无同名 id；三通道统计散在 protodist / appstats / webstats / iograph' },
  { panel: 'knowledge', title: '知识助手', file: 'KnowledgePanel.cs', note: 'v3.70 新增，原型未画' },
  { panel: 'analysis', title: 'AI 分析', file: 'AnalysisInsightPanel.cs', note: 'v3.90 新增，原型未画' },
  { panel: 'ai', title: 'AI Provider', file: 'AiProviderPanel.cs', note: '原型无同名 id；配置入口在原型先用对话框示意' },
  { panel: 'update', title: '更新', file: 'UpdatePanel.cs', note: '原型无同名 id' },
  { panel: 'home', title: '主页', file: 'PanelWorkbenchPage.cs', note: '原型无同名 id' }
];

// 动作域（data-act 前缀 → 章节；顺序即 actions.md 顺序；可多带 acts 覆盖同前缀的不同归属）
const ACTION_SECTIONS = [
  {
    key: 'shell', title: '壳层 · 导航 · 窗口 · 主题',
    prefixes: ['page', 'platform', 'panel', 'pmenu', 'dock', 'goto', 'cmdk', 'win', 'theme', 'accent', 'toast', 'picker'],
    acts: ['toggle-picker'],
    surface: '外壳栏（平台 / 页面 / 主题 / 强调色）、左侧图标轨、顶栏、命令面板、窗口控件、Toast',
    src: ['src/NetLens.UI/MainWindow.cs', 'src/NetLens.UI/ShellChrome.cs', 'src/NetLens.UI/UiTheme.cs', 'src/NetLens.UI/UiZoom.cs', 'src/NetLens.UI/CommandPalette.cs'],
    spec: '§26.2 / §27.1 / §30'
  },
  {
    key: 'capture', title: '采集控制与通道开关',
    prefixes: ['capture', 'breakpoint', 'bpf', 'svc', 'web', 'import'],
    acts: ['toggle-capture'],
    surface: '主工具栏（开始 / 停止 / 挂机 / 重开 / 清空 / 断点 / 捕获过滤）、状态栏服务开关、导入文件',
    src: ['src/NetLens.UI/CapturePage.cs', 'src/NetLens.UI/TxnWorkbenchPage.cs', 'src/NetLens.UI/CaptureViewModel.cs'],
    spec: '§28.1 / §29.2 / §29.3 / §29.4'
  },
  {
    key: 'session', title: '会话管理',
    prefixes: ['sess'],
    surface: '会话管理对话框 / 页面（切换 / 新建 / 保存 / 导出 / 导入 / 删除）',
    src: ['src/NetLens.UI/LibraryPage.cs', 'src/NetLens.UI/MainWindow.cs'],
    spec: '§27.2 / §29.5'
  },
  {
    key: 'dialog', title: '对话框 · 配置中心 · 快捷键改键',
    prefixes: ['proc', 'upstream', 'cfg', 'shortcut'],
    acts: ['open-dialog', 'open-picker', 'dialog-close', 'dialog-save', 'close-apps', 'clear-apps', 'apply-apps', 'toggle-app', 'remove-app'],
    surface: '捕获配置 / 代理 / 二级代理 / 网卡 / 系统进程 / 会话管理 / 配置中心 / 改键弹窗',
    src: ['src/NetLens.UI/ConfigPage.cs', 'src/NetLens.UI/AppPickerDialog.cs', 'src/NetLens.UI/LibraryPage.cs', 'src/NetLens.UI/UiShortcutMap.cs'],
    spec: '§27.3 / §28.1 / §30'
  },
  {
    key: 'workspace', title: '工作台通用（选中 / 详情 / 导出 / 复制）',
    prefixes: ['export', 'copy'],
    acts: ['select-packet', 'close-detail'],
    surface: '包列表选中与详情面板、导出 HAR / 诊断快照 / 面板文本、复制面板文本',
    src: ['src/NetLens.UI/CapturePage.cs', 'src/NetLens.UI/TxnWorkbenchPage.cs', 'src/NetLens.UI/LibraryPage.cs', 'src/NetLens.UI/MainWindow.cs'],
    spec: '§26.2 / §29.6'
  },
  {
    key: 'nic', title: '网卡工作台（easytshark 风格四视图）',
    prefixes: ['nic'],
    surface: '左侧选择列表（网卡）、左侧分类导航、过滤表达式、数据包 / 通信会话 / 统计分析 / 进程分析、底部协议解析树与字节面板',
    src: ['src/NetLens.UI/CapturePage.cs'],
    spec: '§29.6 / §28.1'
  },
  {
    key: 'txn', title: '应用 / Web 工作台（请求表四视图）',
    prefixes: ['txn'],
    surface: '左侧分类导航、过滤表达式、请求列表 / 应用·域名会话 / 统计分析 / 拦截改写、批量解码、底部请求详情',
    src: ['src/NetLens.UI/TxnWorkbenchPage.cs'],
    spec: '§29.6 / §28.1'
  },
  {
    key: 'packet-view', title: '包详情 · 字节查看器 · 上下文菜单',
    prefixes: ['bin', 'hex', 'ctx'],
    acts: ['open-bin', 'open-menu'],
    surface: '二进制 / 文本查看器（行号、标尺、查找、选区备注、来源切换、颜色带）、右键 / 长按上下文菜单',
    src: ['src/NetLens.UI/PacketDetailWindow.cs', 'src/NetLens.UI/HexDumpFormatter.cs', 'src/NetLens.UI/HexTextView.cs', 'src/NetLens.UI/ContextMenuView.cs', 'src/NetLens.UI/PacketContextMenu.cs'],
    spec: '§24.1 / §24.2 / §24.3'
  },
  {
    key: 'sender', title: '发送器 / HTTP 发送器',
    prefixes: ['sender', 'http'],
    surface: 'TCP / UDP 发送器（方案 / 次数 / 间隔 / 启停）、HTTP 发送器（方法 / URL / 头 / 体 / 次数 / 间隔 / 响应查看）',
    src: ['src/NetLens.UI/ComposerPanel.cs'],
    spec: '§26.4.5 / §26.4.6'
  },
  {
    key: 'rules', title: '规则面板与拦截改写队列',
    prefixes: ['rule', 'queue'],
    surface: '拦截器 / 修改器 / 回复器 / 重定向 / 转发规则表、拦截队列放行与丢弃',
    src: ['src/NetLens.UI/RuleShellPanel.cs', 'src/NetLens.UI/RulePanelMapping.cs'],
    spec: '§26.4.3 / §26.4.4 / §26.4.7 / §26.4.9 / §26.4.17'
  },
  {
    key: 'toolbox', title: '工具箱与协议工具',
    prefixes: ['tool', 'proto', 'extract', 'regex', 'radix', 'pwd', 'ts', 'find'],
    surface: '协议工具箱（按协议自适应工具）、编解码 / 提取 / 正则 / 进制 / 密码 / 时间戳 / 查找',
    src: ['src/NetLens.UI/ToolboxPage.cs', 'src/NetLens.UI/HexDumpFormatter.cs'],
    spec: '§26.4.13 / §28.2'
  },
  {
    key: 'panels-analyze', title: '分析类面板（解码 / 比对 / 取值 / 统计 / 日志）',
    prefixes: ['decoder', 'compare', 'value', 'stats', 'log'],
    surface: '解码器、封包比对、取值器、流量统计、运行日志',
    src: ['src/NetLens.UI/DecoderPanel.cs', 'src/NetLens.UI/ComparePanel.cs', 'src/NetLens.UI/ValuesPanel.cs', 'src/NetLens.UI/LogPanel.cs', 'src/NetLens.UI/PanelWorkbenchPage.cs'],
    spec: '§26.4.8 / §26.4.10 / §26.4.11 / §26.4.12 / §26.4.14'
  },
  {
    key: 'services', title: '本地服务与自动化（API / MCP / WebHook / 转发器）',
    prefixes: ['api', 'mcp', 'webhook', 'fwd'],
    surface: 'API 与中控、MCP、WebHook、转发器面板',
    src: ['src/NetLens.UI/ApiPanel.cs', 'src/NetLens.UI/McpPanel.cs', 'src/NetLens.UI/WebHookPanel.cs', 'src/NetLens.UI/ForwarderPanel.cs'],
    spec: '§26.4.15 / §26.4.16 / §26.4.17 / §26.4.18'
  },
  {
    key: 'panels-content', title: '面板内容件（指标条 / 双栏 / 清单 / 代码块 / 字段校验 / 易用性）',
    prefixes: ['follow', 'codegen', 'replay', 'edit', 'mock'],
    acts: ['panel-expand', 'panel-filter-clear'],
    surface: '弹窗面板的内容型交互：追踪流（选流 / 复制重组）、代码生成（语言页签 / 来源请求 / 复制）、批量重放（方案切换 / 启停）、编辑封包（字段校验 / 发送 / 恢复）、Mock 服务器（服务开关 / 规则增删启停）；以及声明式面板的指标条与操作入口（左清单选中项：`follow-pick` / `codegen-pick` / `replay-pick` / `value-pick` / `decoder-pick`）；面板易用性：双栏左清单过滤（`data-role="dp-filter"` 写 `state.dpQuery`，空态「清除过滤」`panel-filter-clear`）、功能坞「放大到弹窗」（`panel-expand`）、相关面板快捷跳转（`PANEL_RELATED`，复用 `panel` 动作）',
    src: ['src/NetLens.UI/PanelWorkbenchPage.cs', 'src/NetLens.UI/WorkspacePanelCatalog.cs'],
    spec: '§26.3.2'
  },
  {
    key: 'wechat', title: '微信与小程序工作台',
    prefixes: ['wx'],
    surface: '环境条、四页签（流量 / 小程序包 / 源码 / 关联）、解码侧栏、存储面板、画像对话框、合规门控',
    src: ['src/NetLens.UI/WeChatPage.cs'],
    spec: '§32（§32.1 门控 / §32.9 状态机）'
  },
  {
    key: 'mobile', title: '移动端原型（只读子集）',
    prefixes: ['m', 'mobile'],
    surface: '移动端顶栏 / 搜索 / 分段筛选 / 更多动作表 / 底部 TabBar / 面板 Sheet',
    src: [],
    note: '客户端当前桌面宿主不含移动端 UI；移动端接入形态见 §23.1、§23.5 与 §29.7',
    spec: '§23.1 / §23.5 / §29.7'
  },
  {
    key: 'sim', title: '原型演示控制条（演示外壳，非产品 UI）',
    prefixes: ['sim'],
    surface: '浏览器外壳顶部「演示控制 · 非产品 UI」条：暂停 / 继续模拟、单步一轮、倍速、重置会话',
    src: [],
    note: '非产品 UI：只存在于 docs/ui-prototype 的演示外壳（MOCK-02 / MOCK-11），实现客户端时不要照搬；真实采集启停见 capture 域与 §28.1，客户端没有「演示倍速 / 重置快照」控件',
    spec: '—（演示约定见 prototype-vs-src.md MOCK-11）'
  }
];

const FORBIDDEN = [
  { id: 'MOCK-01', prototype: 'js/data/*.js（SEED_PACKETS / genNicSeed / WX_FLOW / RULE_DB …）', why: '演示数据生成器，不是数据模型或接口契约', instead: '真实数据来自会话库（SQLite `packets` 表）与各服务用例；UI 读 ViewModel / `TrafficQueryService`' },
  { id: 'MOCK-02', prototype: 'js/core/capture-engine.js（setInterval + 随机模板追加包）', why: '浏览器里模拟抓包节奏，没有采集、归并、归属语义', instead: '`ICaptureService` / `CaptureEngine`（WinDivert · AF_PACKET · 代理）+ `TimestampMerger`' },
  { id: 'MOCK-03', prototype: '`PACKETS.push(...)` / 全局 `state` / `CHANNELS` 内存数组', why: '单页演示的内存状态，刷新即还原（除 localStorage 两项）', instead: '`XxxViewModel : ObservableObject` + `BatchObservableCollection` + 服务用例落库' },
  { id: 'MOCK-04', prototype: '`toast(...)` 作为动作的主要效果（只弹提示无副作用）', why: '原型没有后端；真实动作必须落到用例并改变持久状态', instead: '命令 → 用例 → 服务；提示只是 `INotificationService` 的用户反馈（Toast 规格见 global.md）' },
  { id: 'MOCK-05', prototype: '`localStorage`（`netlens.cmdRecent.v1` / `netlens.uiShortcuts.v1`）', why: '浏览器存储只是演示跨刷新保留', instead: '`SettingsService` / `ISettingsStore` 落盘（快捷键覆盖、命令面板最近使用）' },
  { id: 'MOCK-06', prototype: '`setTimeout` / 700ms 假延迟 / `Date.now()`', why: '演示异步与耗时', instead: '`async/await` + `CancellationToken`；耗时来自真实操作（长任务可取消、UI 不做 >100 ms 同步工作）' },
  { id: 'MOCK-07', prototype: '`data-act` / `data-field` / `data-role` / `data-scroll` 选择器与「全量重渲染」', why: '浏览器事件委托与重绘机制', instead: 'C# 命令（`RelayCommand` / `AsyncCommand`）与绑定属性；控件树增量更新' },
  { id: 'MOCK-08', prototype: '原型 CSS 尺寸（px / 行高 / 圆角）与 `body.style.zoom`', why: 'DOM 像素值不等于桌面端布局约束；缩放只是整页 CSS zoom', instead: 'Avalonia 布局 + `design/tokens/platform-tokens.json` 令牌 + `UiTheme` / `UiZoom`（6 档）' },
  { id: 'MOCK-09', prototype: '`js/pages/spec.js` 右侧「设计规范」面板与面板 `dp-hint` 文案', why: '原型自带的说明性 UI，不是规范条款', instead: '规范以《UI 设计与交互规范》对应章节为准；描述层索引见 README' },
  { id: 'MOCK-10', prototype: '原型 `js/data/tokens.js` 的令牌副本', why: '只是 `design/tokens/platform-tokens.json` 的展示副本', instead: '令牌唯一来源 `design/tokens/platform-tokens.json`；副本一致性由 `tests/contrast.check.js` 校验' },
  { id: 'MOCK-11', prototype: '`js/data/tcp-seq.js`（相对序号 / 重传 / 乱序 / 零窗口的哈希模拟）与演示控制条（`sim-*`、`engineSetSpeed`、`engineResetSession`、`SESSION_BASE` 快照）', why: '浏览器的确定性演示：相对序号以每方向首包为 0，重传 / 乱序 / 零窗口由 FNV-1a 哈希规则决定，不是真实 TCP 重组判定；控制条只改演示定时器与内存快照', instead: '协议树解析出真实 seq / ack / win / flags（§23 协议树、工具箱「序列号分析」），重传与乱序由 `TcpReassembler`（抓包内核）判定；采集启停走 `ICaptureService` / `CaptureEngine`，客户端没有「倍速 / 单步 / 重置快照」产品控件' },
  { id: 'MOCK-12', prototype: '`state.panelDialog` / `openPanel(id)` / `PANEL_SURFACE_DIALOG` / `renderPanelDialog`（把复杂面板塞进模态弹窗）', why: '原型「单页 + 全局 state + 全量重绘」的承载面演示手法，不是客户端 API；弹窗 px 宽度与 z-index 只是浏览器布局近似', instead: '面板放置走 `WorkspacePanelPlacement`（Dock / ToolWindow / MobileSheet）+ `PanelWorkbenchPage` 路由；复杂面板以对话框窗口 / 工具窗承载，按 §26.3.1 的承载面分类（`panels.md` 承载面列）' }
];

/* ─────────────────────────── 3. 动作 / 字段归类 ─────────────────────────── */

const allActs = [...actUsedIn.keys()].sort();
const actSection = new Map();
for (const sec of ACTION_SECTIONS) {
  for (const p of sec.prefixes || []) {
    for (const a of allActs) {
      if ((a === p || a.startsWith(p + '-')) && !actSection.has(a)) actSection.set(a, sec.key);
    }
  }
}
for (const sec of ACTION_SECTIONS) {
  for (const a of sec.acts || []) {
    if (!actUsedIn.has(a)) { fail(`动作域 ${sec.key} 登记了原型不存在的动作 ${a}`); continue; }
    actSection.set(a, sec.key);
  }
}
for (const a of allActs) {
  if (!actSection.has(a)) fail(`data-act「${a}」未归入任何动作域：请在 tools/ui-spec.js 的 ACTION_SECTIONS 补分类`);
}

const actions = allActs.map(act => ({
  act,
  domain: actSection.get(act) || 'unclassified',
  usedIn: [...actUsedIn.get(act)].sort(),
  handledIn: [...(actHandledIn.get(act) || [])].sort()
}));

const fields = listFields.sort().map(f => {
  const seg = f.split('.');
  return {
    field: f,
    root: seg.length > 1 ? (fieldRoots[seg[0]] || seg[0]) : 'state',
    usedIn: [...fieldUsedIn.get(f)].sort()
  };
});

// 对话框字面量必须都在 DIALOGS 名单里
for (const d of dialogLiteral) {
  if (!DIALOGS.some(x => x.dialog === d)) fail(`原型 data-dialog="${d}" 未登记到 tools/ui-spec.js 的 DIALOGS`);
}

/* ─────────────────────────── 4. 生成物渲染 ─────────────────────────── */

const protoPanelCount = panels.length;

function manifestObject() {
  return {
    schema: 'netlens.ui-spec/1',
    layer: 'description',
    normative: true,
    generatedBy: 'tools/ui-spec.js（自动生成，勿手改；改原型后重跑）',
    prototype: {
      entry: PROTO_REL + '/netlens-ui-platforms.html',
      version: protoVersion,
      role: 'ui-demo（视觉与交互演示，非规范；模拟逻辑禁止照搬）'
    },
    authority: AUTHORITY,
    counts: {
      screens: SCREENS.length,
      dialogs: DIALOGS.length,
      panels: protoPanelCount,
      dockPanels: panels.filter(p => p.surface !== 'dialog').length,
      dialogPanels: panels.filter(p => p.surface === 'dialog').length,
      actions: actions.length,
      actionSections: ACTION_SECTIONS.length,
      fields: fields.length
    },
    screens: SCREENS.map(s => ({
      id: s.id, page: s.page, title: s.title, channel: s.channel, desktop: s.desktop,
      route: s.route, spec: s.spec, src: s.src,
      prototypeImpl: s.desktop ? 'js/pages/desktop.js / js/pages/wechat.js / js/pages/mobile.js' : 'js/pages/mobile.js'
    })),
    dialogs: DIALOGS.map(d => ({ id: d.id, dialog: d.dialog, title: d.title, src: d.src, spec: d.spec })),
    panels: panels.map(p => {
      const m = PANEL_SRC[p.id];
      return {
        id: p.id, title: p.title, group: p.group, channel: p.channel, mobile: p.mobile, body: p.body,
        surface: p.surface,
        srcPanel: m ? m.panel : null,
        srcFile: m ? 'src/NetLens.UI/' + m.file : null,
        note: m ? (m.note || '') : '仅原型演示（客户端 WorkspacePanelCatalog 未注册同名面板）'
      };
    }),
    srcOnlyPanels: SRC_ONLY_PANELS.map(p => ({ panel: p.panel, title: p.title, file: 'src/NetLens.UI/' + p.file, note: p.note })),
    actionSections: ACTION_SECTIONS.map(s => ({
      key: s.key, title: s.title, count: actions.filter(a => a.domain === s.key).length,
      src: s.src, spec: s.spec, surface: s.surface, note: s.note || ''
    })),
    actions,
    fields,
    forbidden: FORBIDDEN
  };
}

const GEN_HEAD = [
  '<!-- 生成文件：node tools/ui-spec.js 自动生成，请勿手改；改了原型 / tools/ui-spec.js 后重跑 -->',
  ''
].join('\n');

function renderPanelsMd() {
  const byCh = { all: [], nic: [], app: [], web: [] };
  for (const p of panels) (byCh[p.channel] = byCh[p.channel] || []).push(p);
  const chLabel = { all: '三通道共用', nic: '网卡通道', app: '应用通道', web: 'Web 通道' };
  const L = [];
  L.push('<!-- 生成文件：node tools/ui-spec.js 自动生成，请勿手改 -->');
  L.push('# 面板目录（原型 PANEL_DEFS → 客户端落点）');
  L.push('');
  L.push('> **层级**：描述层 · 规范（`docs/ui-spec/`）｜**来源**：`docs/ui-prototype/js/data/panel-data.js` 的 `PANEL_DEFS`（原型 v' + protoVersion + '，UI 演示层）');
  L.push('> **用途**：在原型里看到某个右侧功能坞 / 工具菜单面板，来这里查它属于哪个通道、哪个分组、以什么承载面打开（右侧功能坞还是弹窗）、移动端是否可用、客户端由谁实现。');
  L.push('> **边界**：原型 ' + protoPanelCount + ' 个面板是「三通道演示目录」（Wireshark / easytshark / FatbeansCreater / Reqable 风格）；客户端 `WorkspacePanelCatalog.cs` 实际注册了 23 个面板（§26.4）。');
  L.push('> **承载面（§26.3.1，原型 v' + protoVersion + '）**：`dock` = 右侧功能坞（内容少：只读表 / 少量开关）；`dialog` = 模态弹窗（内容多且复杂：多页签、长文本 / 大段输出、列表 + 编辑 / 发送复合、并排对照）。`dialog` 面板**不要**塞进右侧功能坞；移动端没有右侧功能坞与弹窗，一律全屏 Sheet。');
  L.push('> 「客户端对应」列只是映射提示，**冲突时以 `src/NetLens.UI/WorkspacePanelCatalog.cs` 为准**；「—」= 原型演示面板，客户端当前没有同名注册面板。');
  L.push('');
  L.push('## 统计');
  L.push('');
  L.push('| 项 | 值 |');
  L.push('|---|---|');
  L.push(`| 原型面板总数 | ${protoPanelCount} |`);
  for (const g of panelGroups) L.push(`| 分组 ${g.label}（\`${g.key}\`） | ${panels.filter(p => p.group === g.key).length} |`);
  for (const k of Object.keys(byCh)) L.push(`| 通道 ${chLabel[k] || k}（\`ch=${k}\`） | ${byCh[k].length} |`);
  L.push(`| 移动端可用（\`mobile:true\`） | ${panels.filter(p => p.mobile).length} |`);
  L.push(`| 承载面 · 右侧功能坞（\`dock\`） | ${panels.filter(p => p.surface === 'dock').length} |`);
  L.push(`| 承载面 · 模态弹窗（\`dialog\`） | ${panels.filter(p => p.surface === 'dialog').length} |`);
  L.push(`| 客户端已注册（可映射到 src 面板） | ${panels.filter(p => PANEL_SRC[p.id] && PANEL_SRC[p.id].panel).length}（去重后 ${new Set(panels.filter(p => PANEL_SRC[p.id] && PANEL_SRC[p.id].panel).map(p => PANEL_SRC[p.id].panel)).size} 个客户端面板） |`);
  L.push('');
  L.push('## 通道与分组对照');
  L.push('');
  L.push('| 分组 key | 名称 | 说明 |');
  L.push('|---|---|---|');
  const gDesc = {
    classify: '分类管理（列表 / 会话 / 统计总览）',
    analyze: '分析（统计 / 比对 / 取值 / 专家 / 追踪）',
    modify: '改写（拦截 / 修改 / 回复 / 重定向）',
    send: '发送（构造发送 / 重放 / HTTP / 方案 / 集合）',
    service: '服务（网卡 / 代理 / 证书 / API / MCP / WebHook / 转发）',
    tool: '工具（解码器 / 工具箱 / 脚本 / 导入导出 / 代码生成）'
  };
  for (const g of panelGroups) L.push(`| \`${g.key}\` | ${cell(g.label)} | ${cell(gDesc[g.key] || '')} |`);
  L.push('');
  for (const ch of ['all', 'nic', 'app', 'web']) {
    L.push(`## ${chLabel[ch] || ch}（\`ch=${ch}\`，${(byCh[ch] || []).length} 个）`);
    L.push('');
    L.push('| 面板 id | 标题 | 分组 | 承载面 | 移动端 | 客户端对应（面板 id / 文件） | 备注 |');
    L.push('|---|---|---|---|---|---|---|');
    for (const p of byCh[ch] || []) {
      const m = PANEL_SRC[p.id];
      const target = m ? (`\`${m.panel || '—'}\` · \`src/NetLens.UI/${m.file}\``) : '—';
      const note = p.body ? [`body=\`${p.body}\``, m ? (m.note || '已注册面板') : '仅原型演示'].join('；') : (m ? (m.note || '已注册面板') : '仅原型演示');
      L.push(`| \`${p.id}\` | ${cell(p.title)} | ${p.group} | ${SURFACE_LABEL[p.surface] || p.surface} | ${p.mobile ? '是' : '否'} | ${target} | ${cell(note)} |`);
    }
    L.push('');
  }
  L.push('## 客户端已注册、原型无同名面板（不要因为原型没画就不实现）');
  L.push('');
  L.push('| 客户端面板 id | 标题 | 文件 | 说明 |');
  L.push('|---|---|---|---|');
  for (const p of SRC_ONLY_PANELS) L.push(`| \`${p.panel}\` | ${cell(p.title)} | \`src/NetLens.UI/${p.file}\` | ${cell(p.note)} |`);
  L.push('');
  L.push('> 客户端注册面板全量清单（23 个）见 `src/NetLens.UI/WorkspacePanelCatalog.cs`；分组为 Inspect / Modify / Send / Analyze / Tool / Service / System（§26.3）。');
  L.push('');
  return L.join('\n');
}

function renderActionsMd() {
  const L = [];
  L.push('<!-- 生成文件：node tools/ui-spec.js 自动生成，请勿手改 -->');
  L.push('# 动作字典（`data-act` → 界面域 → 客户端落点）');
  L.push('');
  L.push('> **层级**：描述层 · 规范（`docs/ui-spec/`）｜**来源**：`docs/ui-prototype/js/**` 与入口 HTML 里的 `data-act="…"`');
  L.push(`> **统计**：${actions.length} 个动作 · ${ACTION_SECTIONS.length} 个域 · 全部有原型处理器（\`case\` 分支 / \`wxAction\`）。`);
  L.push('> **用法**：原型里看到一个按钮带 `data-act="xxx"` → 在下表按域定位 → 读域头「客户端落点 / 规范锚点」→ 到对应 `src/NetLens.UI/*.cs` 实现。');
  L.push('> **禁止**：把原型的 `case` 分支（改 `state`、`toast`、`render()`）照搬成 C#；真实行为见《UI 设计与交互规范》对应章节与 `src/NetLens.UI`。');
  L.push('');
  L.push('## 域总览');
  L.push('');
  L.push('| 域 key | 名称 | 动作数 | 承载界面 | 客户端落点（src） | 规范锚点 |');
  L.push('|---|---|---|---|---|---|');
  for (const s of ACTION_SECTIONS) {
    const cnt = actions.filter(a => a.domain === s.key).length;
    const srcCell = s.src.length ? s.src.map(x => '`' + x.replace('src/', '') + '`').join('<br>') : '—（客户端无桌面端对应）';
    L.push(`| \`${s.key}\` | ${cell(s.title)} | ${cnt} | ${cell(s.surface)} | ${srcCell} | ${cell(s.spec)} |`);
  }
  L.push('');
  let idx = 0;
  for (const s of ACTION_SECTIONS) {
    const list = actions.filter(a => a.domain === s.key);
    L.push(`## ${++idx}. ${s.title}（\`${s.key}\`，${list.length} 个）`);
    L.push('');
    L.push(`- **承载界面**：${s.surface}`);
    L.push(`- **客户端落点**：${s.src.length ? s.src.map(x => '`' + x + '`').join(' · ') : '—'}${s.note ? '；' + s.note : ''}`);
    L.push(`- **规范锚点**：《UI 设计与交互规范》${s.spec}`);
    L.push('');
    L.push('| `data-act` | 原型出现位置 | 原型处理器 |');
    L.push('|---|---|---|');
    for (const a of list) {
      L.push(`| \`${a.act}\` | ${a.usedIn.map(x => '`' + x + '`').join('、')} | ${a.handledIn.map(x => '`' + x + '`').join('、') || '—'} |`);
    }
    L.push('');
  }
  return L.join('\n');
}

function renderFieldsMd() {
  const L = [];
  L.push('<!-- 生成文件：node tools/ui-spec.js 自动生成，请勿手改 -->');
  L.push('# 输入字段字典（`data-field` → 原型表单根）');
  L.push('');
  L.push('> **层级**：描述层 · 规范（`docs/ui-spec/`）｜**来源**：`docs/ui-prototype/js/**` 里的 `data-field="…"`（含 `cap.<k>` / `services.<k>` 动态展开）');
  L.push(`> **统计**：${fields.length} 个字段。`);
  L.push('> **用法**：原型输入框写回通过 `setField`（`js/core/helpers.js`）按 `FIELD_ROOTS`（`js/data/panel-data.js`，`wx` 在 `js/data/wechat.js` 挂载）落到演示对象。');
  L.push('> **禁止**：把这里的字段路径与根对象名当成 C# 配置键 / ViewModel 属性名；真实设置键、默认值与校验见 `src/NetLens.UI/ConfigPage.cs` / `ComposerPanel.cs` 与设置模块（§27.3）。');
  L.push('');
  L.push('| 字段路径 | 原型根对象 | 出现位置 |');
  L.push('|---|---|---|');
  for (const f of fields) L.push(`| \`${f.field}\` | \`${f.root}\` | ${f.usedIn.map(x => '`' + x + '`').join('、')} |`);
  L.push('');
  return L.join('\n');
}

function renderAll() {
  return new Map([
    ['manifest.json', JSON.stringify(manifestObject(), null, 2) + '\n'],
    ['panels.md', renderPanelsMd()],
    ['actions.md', renderActionsMd()],
    ['fields.md', renderFieldsMd()]
  ]);
}

/* ─────────────────────────── 5. 校验（--check） ─────────────────────────── */

function checkSpec() {
  // 5.1 生成物与当前原型一致
  const want = renderAll();
  for (const name of GEN_FILES) {
    const p = path.join(SPEC, name);
    if (!fs.existsSync(p)) { fail(`缺少生成文件 ${SPEC_REL}/${name}（运行 node tools/ui-spec.js）`); continue; }
    const got = readText(p).replace(/\r\n/g, '\n');
    if (got !== want.get(name)) fail(`${SPEC_REL}/${name} 与原型不一致（运行 node tools/ui-spec.js 重新生成）`);
  }

  // 5.2 原型 UI 层的非规范标注
  for (const f of protoJs) {
    const s = readText(f);
    if (!s.includes(JS_BANNER_MARK)) fail(`${relProto(f)} 缺少「${JS_BANNER_MARK}」banner（UI 演示代码必须显式标注非规范）`);
    if (!s.includes('docs/ui-spec/README.md')) fail(`${relProto(f)} banner 未指向 docs/ui-spec/README.md`);
  }
  for (const f of protoCss) {
    if (!readText(f).includes(CSS_BANNER_MARK)) fail(`${relProto(f)} 缺少「${CSS_BANNER_MARK}」banner`);
  }
  if (!protoHtml.includes('docs/ui-spec/README.md')) fail('原型入口 HTML 未指向 docs/ui-spec/README.md');
  if (!protoHtml.includes('changelog.md')) fail('原型入口 HTML 未指向 docs/ui-spec/changelog.md');
  if (/^\s*- v3\.(1\d|2\d)：/m.test(protoHtml)) fail('原型入口 HTML 仍内嵌版本变更长注释：已迁到 docs/ui-spec/changelog.md，HTML 只留短头');

  // 5.3 描述层文件与锚点
  const required = ['README.md', 'screens.md', 'global.md', 'panels.md', 'actions.md', 'fields.md', 'prototype-vs-src.md', 'changelog.md', 'manifest.json'];
  for (const name of required) {
    if (!fs.existsSync(path.join(SPEC, name))) fail(`缺少描述层文件 ${SPEC_REL}/${name}`);
  }
  const readSpec = n => (fs.existsSync(path.join(SPEC, n)) ? readText(path.join(SPEC, n)) : '');
  const readme = readSpec('README.md');
  for (const name of required) {
    if (name !== 'README.md' && !readme.includes(name)) fail(`README.md 未索引 ${name}`);
  }
  const screens = readSpec('screens.md');
  for (const s of SCREENS) {
    if (!screens.includes(`<a id="${s.anchor}"></a>`)) fail(`screens.md 缺少页面锚点 <a id="${s.anchor}"></a>（${s.id}）`);
    if (!screens.includes(s.id)) fail(`screens.md 未出现页面 ID ${s.id}`);
  }
  const globalMd = readSpec('global.md');
  for (const d of DIALOGS) {
    if (!globalMd.includes(`<a id="${d.anchor}"></a>`)) fail(`global.md 缺少对话框锚点 <a id="${d.anchor}"></a>（${d.id}）`);
    if (!globalMd.includes(d.id)) fail(`global.md 未出现对话框 ID ${d.id}`);
  }
  const anti = readSpec('prototype-vs-src.md');
  for (const f of FORBIDDEN) {
    if (!anti.includes(f.id)) fail(`prototype-vs-src.md 缺少反误判条目 ${f.id}`);
  }
  if (!readSpec('changelog.md').includes('v' + protoVersion)) fail('changelog.md 缺少原型版本记录（应含 v' + protoVersion + '）');
  for (const n of ['screens.md', 'global.md']) {
    if (!readSpec(n).includes('26.3.1')) fail(`${n} 未引用承载面规则 §26.3.1（面板承载面：功能坞 vs 弹窗）`);
  }
  const panelsMd = readSpec('panels.md');
  for (const p of panels) {
    if (!panelsMd.includes('`' + p.id + '`')) fail(`panels.md 未列面板 ${p.id}`);
  }
  if (!panelsMd.includes('弹窗（dialog）') || !panelsMd.includes('功能坞（dock）')) fail('panels.md 缺少承载面列（dock / dialog）');
  const protoReadme = path.join(PROTO, 'README.md');
  if (!fs.existsSync(protoReadme)) fail('缺少 docs/ui-prototype/README.md（UI 层入口说明）');
  else if (!readText(protoReadme).includes('docs/ui-spec/README.md')) fail('docs/ui-prototype/README.md 未指向 docs/ui-spec/README.md');
}

/* ─────────────────────────── 6. 主流程 ─────────────────────────── */

if (CHECK) {
  // 生成物一致性检查也需要按当前原型重建（此时不写盘）
  checkSpec();
  if (errors.length) {
    for (const e of errors) console.log('✗ ' + e);
    console.log(`\nui-spec 校验失败：${errors.length} 项`);
    process.exit(1);
  }
  console.log(`✓ ui-spec 校验通过：${actions.length} 动作 / ${fields.length} 字段 / ${protoPanelCount} 面板 / ${SCREENS.length} 页面 / ${DIALOGS.length} 对话框；生成物与原型一致，banner 与锚点齐全`);
} else {
  const out = renderAll();
  fs.mkdirSync(SPEC, { recursive: true });
  for (const [name, content] of out) {
    const p = path.join(SPEC, name);
    const old = fs.existsSync(p) ? readText(p).replace(/\r\n/g, '\n') : null;
    if (old !== content) fs.writeFileSync(p, content, 'utf8');
    console.log(`${old === content ? '=' : '✎'} ${SPEC_REL}/${name}`);
  }
  console.log(`✓ 已生成：${actions.length} 动作 / ${fields.length} 字段 / ${protoPanelCount} 面板（原型 v${protoVersion}）`);
  if (errors.length) {
    for (const e of errors) console.log('✗ ' + e);
    process.exit(1);
  }
}
