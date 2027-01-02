/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.24）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 面板注册、分组、规则/发送/取值/比对/日志/解码器/配置数据
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 7.0 v3.0 工作台：面板注册 · 规则 · 发送 · 工具 · 本地服务（对应架构 §26）
 *  - 面板清单显式注册（§26.3 W1），UI 只按描述符渲染，不写 18 份 if/else
 *  - 所有按钮都落到 state 并重渲染；仅原型演示，不联网、不落盘
 * ========================================================================= */
/* =========================================================================
 * 7.0 v3.6 面板目录：三通道各一套，统一六分组（分类管理 / 分析 / 改写 / 发送 / 服务 / 工具）
 *  参考依据 —— 网卡：Wireshark / easytshark；应用：FatbeansCreater（配置项名对齐：
 *  Intercept/Modifier/Redirect/Responser/SenderScheme/Value/ListFilter/ProxyLevel2）；
 *  Web：Reqable + Fatbeans（会话分类、断点、重写、Mock、上游代理、证书、集合与环境）。
 *  字段：id 唯一；body = 复用已渲染函数（缺省同 id）；ch = 归属通道（all = 三通道共用）；
 *  mobile = 移动端可用；其余新面板只写 spec（js/panels/spec-panels.js），不再复制 HTML。
 * ========================================================================= */
const PANEL_DEFS = [
  /* —— 三通道共用 —— */
  { id:'detail',    title:'详情',        icon:'pulse',   group:'classify', ch:'all', mobile:true },
  { id:'packet',    title:'封包',        icon:'cube',    group:'classify', ch:'all', mobile:true },
  { id:'toolbox',   title:'工具箱',      icon:'gear',    group:'tool',     ch:'all', mobile:true },
  { id:'log',       title:'运行日志',    icon:'menu',    group:'tool',     ch:'all', mobile:true },

  /* —— 网卡通道（Wireshark / easytshark）—— */
  { id:'protocols', title:'协议分层',    icon:'menu',    group:'classify', ch:'nic', mobile:true },
  { id:'endpoints', title:'端点统计',    icon:'apps',    group:'classify', ch:'nic', mobile:true },
  { id:'conv',      title:'会话与流',    icon:'share',   group:'classify', ch:'nic' },
  { id:'resolve',   title:'名称解析',    icon:'diag',    group:'classify', ch:'nic' },
  { id:'expert',    title:'专家信息',    icon:'stop',    group:'analyze',  ch:'nic', mobile:true },
  { id:'iograph',   title:'吞吐与 IO',   icon:'pulse',   group:'analyze',  ch:'nic' },
  { id:'protodist', title:'协议分布',    icon:'menu',    group:'analyze',  ch:'nic' },
  { id:'follow',    title:'追踪流',      icon:'send',    group:'analyze',  ch:'nic' },
  { id:'editpkt',   title:'编辑封包',    icon:'sliders', group:'modify',   ch:'nic' },
  { id:'dedup',     title:'去重与标注',  icon:'check',   group:'modify',   ch:'nic' },
  { id:'composer',  title:'构造发送',    icon:'play',    group:'send',     ch:'nic' },
  { id:'replay',    title:'批量重放',    icon:'send',    group:'send',     ch:'nic' },
  { id:'nic',       title:'网卡与过滤器', icon:'diag',   group:'service',  ch:'nic' },
  { id:'geo',       title:'地址与地理库', icon:'share',  group:'service',  ch:'nic' },
  { id:'nicca',     title:'证书与解密',  icon:'gear',    group:'service',  ch:'nic' },
  { id:'pcap',      title:'存储与导出',  icon:'cube',    group:'service',  ch:'nic' },
  { id:'decoder',   title:'解码器',      icon:'gear',    group:'tool',     ch:'nic' },
  { id:'pcapfile',  title:'文件与命令行', icon:'menu',   group:'tool',     ch:'nic' },
  { id:'lua',       title:'插件与脚本',  icon:'cube',    group:'tool',     ch:'nic' },

  /* —— 应用通道（FatbeansCreater）—— */
  { id:'applist',   title:'应用与进程',  icon:'apps',    group:'classify', ch:'app' },
  { id:'listfilter',title:'列表过滤',    icon:'stop',    group:'classify', ch:'app', mobile:true },
  { id:'appstats',  title:'应用流量',    icon:'diag',    group:'classify', ch:'app' },
  { id:'values',    title:'取值器',      icon:'apps',    group:'analyze',  ch:'app' },
  { id:'compare',   title:'封包比对',    icon:'menu',    group:'analyze',  ch:'app', mobile:true },
  { id:'appexpert', title:'专家信息',    icon:'stop',    group:'analyze',  ch:'app', body:'expert' },
  { id:'apptime',   title:'时序与耗时',  icon:'clock',   group:'analyze',  ch:'app' },
  { id:'intercept', title:'拦截器',      icon:'stop',    group:'modify',   ch:'app' },
  { id:'modifier',  title:'修改器',      icon:'sliders', group:'modify',   ch:'app' },
  { id:'responder', title:'回复器',      icon:'chevron', group:'modify',   ch:'app' },
  { id:'redirect',  title:'重定向',      icon:'share',   group:'modify',   ch:'app' },
  { id:'appsend',   title:'封包发送',    icon:'play',    group:'send',     ch:'app', body:'composer' },
  { id:'http',      title:'HTTP 发送器', icon:'send',    group:'send',     ch:'app' },
  { id:'scheme',    title:'发送方案',    icon:'clock',   group:'send',     ch:'app' },
  { id:'forwarder', title:'转发器',      icon:'chevron', group:'service',  ch:'app' },
  { id:'proxy2',    title:'二级代理',    icon:'share',   group:'service',  ch:'app' },
  { id:'webhook',   title:'WebHook',     icon:'pulse',   group:'service',  ch:'app', mobile:true },
  { id:'mcp',       title:'AI-MCP',      icon:'cube',    group:'service',  ch:'app', mobile:true },
  { id:'api',       title:'API 与中控',  icon:'diag',    group:'service',  ch:'app', mobile:true },
  { id:'codec',     title:'编解码插件',  icon:'gear',    group:'tool',     ch:'app' },
  { id:'publish',   title:'打包与授权',  icon:'cube',    group:'tool',     ch:'app' },

  /* —— Web 通道（Reqable + Fatbeans）—— */
  { id:'websess',   title:'会话分类',    icon:'apps',    group:'classify', ch:'web' },
  { id:'webfilter', title:'过滤器',      icon:'stop',    group:'classify', ch:'web', mobile:true },
  { id:'webws',     title:'WS / SSE 流', icon:'pulse',   group:'classify', ch:'web' },
  { id:'waterfall', title:'时间线与瀑布', icon:'clock',  group:'analyze',  ch:'web' },
  { id:'webstats',  title:'状态与耗时',  icon:'diag',    group:'analyze',  ch:'web' },
  { id:'webcompare',title:'请求比对',    icon:'menu',    group:'analyze',  ch:'web', body:'compare' },
  { id:'webvalues', title:'取值器',      icon:'apps',    group:'analyze',  ch:'web', body:'values' },
  { id:'webbreak',  title:'断点',        icon:'stop',    group:'modify',   ch:'web', body:'intercept' },
  { id:'webrewrite',title:'重写规则',    icon:'sliders', group:'modify',   ch:'web', body:'modifier' },
  { id:'webmock',   title:'Mock 回复',   icon:'chevron', group:'modify',   ch:'web', body:'responder' },
  { id:'webrdr',    title:'重定向',      icon:'share',   group:'modify',   ch:'web', body:'redirect' },
  { id:'webhttp',   title:'HTTP 发送/API 测试', icon:'send', group:'send', ch:'web', body:'http' },
  { id:'collection',title:'集合与环境',  icon:'cube',    group:'send',     ch:'web' },
  { id:'mockserver',title:'Mock 服务器', icon:'gear',    group:'service',  ch:'web' },
  { id:'upstream',  title:'上游与代理',  icon:'share',   group:'service',  ch:'web' },
  { id:'webca',     title:'证书与 HTTPS', icon:'gear',   group:'service',  ch:'web' },
  { id:'webforward',title:'转发器',      icon:'chevron', group:'service',  ch:'web', body:'forwarder' },
  { id:'webexport', title:'导入导出',    icon:'share',   group:'tool',     ch:'web' },
  { id:'codegen',   title:'代码生成',    icon:'cube',    group:'tool',     ch:'web' }
];
/* 面板可见性（v3.6）= 通道归属；移动端另看 mobile 标记（renderPanelBody 会给不可用提示） */
function panelVisible(d){ return d.ch === 'all' || d.ch === state.captureMode; }
/* v3.23：面板承载面（规范 §26.3.1「内容少 → 右侧功能坞；内容多且复杂 → 弹窗」）——
 * dock   = 右侧功能坞（只读表 / 少量开关 / 单列可容纳）
 * dialog = 模态弹窗（多页签、长文本或大段输出、列表 + 编辑/发送复合、并排对照、宽表单）
 * 判定维度：① 多行文本 / 代码 / 请求体编辑或大段输出 ② 内部多页签 ③ 列表 + 详细编辑/发送/测试复合
 *          ④ 并排对照 ⑤ 单列表格需要横向滚动才能读。命中任一 → dialog。
 * 列表只写「dialog」面板 id；其余默认 dock。客户端落点：右侧功能坞 / 对话框窗口（§26.3.1）。 */
const PANEL_SURFACE_DIALOG = [
  /* 三通道共用 */
  'packet', 'toolbox',
  /* 网卡通道 */
  'follow', 'editpkt', 'composer', 'replay', 'nic', 'decoder',
  /* 应用通道 */
  'values', 'compare', 'intercept', 'modifier', 'responder', 'redirect', 'appsend', 'http', 'scheme', 'forwarder',
  /* Web 通道 */
  'webcompare', 'webvalues', 'webbreak', 'webrewrite', 'webmock', 'webrdr', 'webhttp', 'collection', 'mockserver', 'webforward', 'codegen'
];
const PANEL_BY_ID = {};
PANEL_DEFS.forEach(p => { PANEL_BY_ID[p.id] = p; });
PANEL_DEFS.forEach(d => { d.surface = PANEL_SURFACE_DIALOG.indexOf(d.id) >= 0 ? 'dialog' : 'dock'; });
/* 六分组固定顺序（Wireshark/Fatbeans/Reqable 的通用分层），三通道共用同一套标签 */
const PANEL_GROUPS = [
  ['classify','分类管理'], ['analyze','分析'], ['modify','改写'],
  ['send','发送'], ['service','服务'], ['tool','工具']
];
const GROUP_NAME = {};
PANEL_GROUPS.forEach(([k, label]) => { GROUP_NAME[k] = label; });
/* 当前通道可见面板（菜单、坞脚标用同一份，避免两处各算一次） */
function channelPanels(){
  return PANEL_DEFS.filter(d => panelVisible(d));
}
/* v3.23：当前通道「轻量面板」= 右侧功能坞页签只列这些（复杂面板走弹窗，不占坞页签） */
function dockPanels(){
  return channelPanels().filter(d => d.surface !== 'dialog');
}
/* v3.26：面板底部「相关面板」快捷跳转表（每项 2–3 个同通道或三通道共用面板，最多 7 个候选；
 * 渲染时按当前通道可见性（桌面再按 mobile 过滤）裁剪——跨通道项自动不出现，缺省面板不显示该行） */
const PANEL_RELATED = {
  /* 三通道共用 */
  detail:['packet','follow','editpkt','compare','webcompare','values','webvalues'],
  packet:['detail','follow','editpkt','toolbox'],
  toolbox:['values','webvalues','codec','decoder'],
  log:['expert','appexpert','detail'],
  /* 网卡通道 */
  protocols:['endpoints','conv','expert'],
  endpoints:['protocols','conv','geo'],
  conv:['follow','endpoints','protocols'],
  resolve:['endpoints','geo'],
  expert:['protocols','log','follow'],
  iograph:['expert','protodist'],
  protodist:['protocols','iograph'],
  follow:['conv','editpkt','detail'],
  editpkt:['follow','detail','packet'],
  dedup:['expert','editpkt'],
  composer:['replay','follow'],
  replay:['composer','follow'],
  nic:['protocols','resolve'],
  geo:['endpoints','resolve'],
  nicca:['follow','pcap'],
  pcap:['pcapfile','nic'],
  decoder:['toolbox','lua'],
  pcapfile:['pcap','lua'],
  lua:['decoder','pcapfile'],
  /* 应用通道 */
  applist:['listfilter','appstats','intercept'],
  listfilter:['applist','intercept'],
  appstats:['apptime','applist'],
  values:['compare','codec','appexpert'],
  compare:['values','appexpert'],
  appexpert:['log','values'],
  apptime:['appstats','compare'],
  intercept:['modifier','responder','redirect'],
  modifier:['intercept','responder'],
  responder:['intercept','modifier'],
  redirect:['modifier','intercept'],
  appsend:['http','scheme'],
  http:['appsend','scheme'],
  scheme:['appsend','http'],
  forwarder:['webhook','proxy2'],
  proxy2:['forwarder','webhook'],
  webhook:['forwarder','mcp'],
  mcp:['api','webhook'],
  api:['mcp','webhook'],
  codec:['values','toolbox'],
  publish:['codec','scheme'],
  /* Web 通道 */
  websess:['webfilter','waterfall','webstats'],
  webfilter:['websess','waterfall'],
  webws:['websess','webmock'],
  waterfall:['webstats','websess'],
  webstats:['waterfall','websess'],
  webcompare:['webvalues','waterfall'],
  webvalues:['webcompare','codegen'],
  webbreak:['webrewrite','webmock','webrdr'],
  webrewrite:['webbreak','webmock'],
  webmock:['webrewrite','mockserver'],
  webrdr:['webrewrite','webbreak'],
  webhttp:['codegen','collection','mockserver'],
  collection:['webhttp','codegen'],
  mockserver:['webmock','webhttp'],
  upstream:['webca','webfilter'],
  webca:['upstream','webhttp'],
  webforward:['mockserver','upstream'],
  webexport:['collection','codegen'],
  codegen:['webhttp','collection','webvalues']
};
/* v3.23：打开面板的唯一入口——按承载面分流（工具二级菜单 / 命令面板 / 深链 / 右键与快捷键直达共用）：
 *   surface = dialog → 模态弹窗（state.panelDialog，由 components/dialogs.js 渲染，内容复用 renderPanelBody）
 *   surface = dock   → 右侧功能坞（state.dockPanel + 展开）
 * 移动端没有右侧功能坞：一律走全屏 Sheet（mobilePanel），不受 surface 影响。 */
function openPanel(id){
  const def = PANEL_BY_ID[id];
  if (!def || !panelVisible(def)) return false;
  state.menuGroup = null;
  if (META[state.platform] && META[state.platform].desktop && def.surface === 'dialog'){
    state.dialog = null;
    state.panelDialog = id;                       /* 与普通对话框互斥：同一时刻只渲染最上层一个模态 */
  } else {
    state.panelDialog = null;
    state.dockPanel = id;
    state.dockOpen = true;
  }
  render();
  return true;
}
const PKT_STATUS = {
  pass:     { label:'放行',   cls:'stt-pass' },
  blocked:  { label:'已拦截', cls:'stt-blocked' },
  modified: { label:'已修改', cls:'stt-mod' },
  sent:     { label:'已发送', cls:'stt-sent' }
};
/* 规则存储（正式实现：IRuleStore，kind 区分；启用态在规则行，服务开关在 RuntimeServiceState） */
const RULE_DB = {
  intercept: [
    { id:1, name:'微信同步请求', cond:'host contains api.weixin.qq.com', pass:'len < 256', on:true },
    { id:2, name:'上传接口拦截', cond:'method == POST && path contains upload', pass:'—', on:false },
    { id:3, name:'静态资源拦截', cond:'path ends .map && host contains cdn.', pass:'—', on:true },
    { id:4, name:'埋点上报拦截', cond:'host contains trace.example.com', pass:'len < 64', on:false }
  ],
  modifier: [
    { id:1, name:'替换 User-Agent', cond:'http.user-agent', act:'replace', on:true },
    { id:2, name:'注入调试头', cond:'http.header', act:'insert', on:true },
    { id:3, name:'删除 If-None-Match', cond:'http.if-none-match', act:'delete', on:false }
  ],
  responder: [
    { id:1, name:'固定 200 应答', cond:'host ends api.test.local', act:'200 application/json', on:false },
    { id:2, name:'模拟 503 降级', cond:'path contains /fallback', act:'503 text/plain', on:false }
  ],
  redirect: [
    { id:1, name:'埋点域名重定向', cond:'*.trace.example.com:443', act:'127.0.0.1:8888', on:true },
    { id:2, name:'测试网关指向本地', cond:'host ends api.test.local', act:'127.0.0.1:8080', on:false }
  ],
  forwarder: [
    { id:1, name:'全部 HTTPS', cond:'tcp.port == 443', on:true },
    { id:2, name:'钉钉 RPC', cond:'host contains api.dingtalk.com', on:true },
    { id:3, name:'更新服务', cond:'host contains update.googleapis.com', on:false }
  ]
};
/* 拦截队列（断点命中后待决）：后 3 条取自 v3.18 扩量后的真实 blocked 包 */
const _BLOCKED_SEQ = SEED_PACKETS.filter(p => p.status === 'blocked').map(p => p.seq);
const INTERCEPT_QUEUE = [
  { id:1, seq:1043, summary:'POST api.weixin.qq.com/v1/upload' },
  { id:2, seq:1040, summary:'POST api.dingtalk.com/rpc/msg' },
  ..._BLOCKED_SEQ.slice(0, 3).map((seq, i) => ({ id: i + 3, seq: seq, summary: ['GET cdn.jsdelivr.net/npm/vue.min.js.map', 'POST api.weixin.qq.com/v1/report', 'GET edge.microsoft.com/edge/update'][i] || 'GET example.org/' }))
];
/* 发送器 / HTTP 发送器 */
const SENDER = {
  proto:'tcp', loop:'list', count:0, iMin:20, iMax:120, running:false, sent:0, failed:0, scheme:'默认方案', status:'',
  items:[{ id:1, label:'#1042 GET www.google.com' },{ id:2, label:'#1039 GET api.weixin.qq.com/v1/sync' },
         { id:3, label:'#1091 POST api.dingtalk.com/rpc/msg' },{ id:4, label:'#1102 GET cdn.jsdelivr.net/npm/vue.js' },
         { id:5, label:'#1118 POST update.googleapis.com/service' }]
};
const HTTP_SENDER = {
  running:false, stopping:false, sent:0, method:'POST', url:'http://api.example.com/v1/echo',
  headers:'Content-Type: application/json\nX-Debug: 1', body:'{"hello":"netlens"}', resp:'',
  /* v3.21：对齐 src ComposerPanel——次数 / 间隔毫秒、状态行、最近响应（查看响应窗口用） */
  count:1, intervalMs:0, status:'', last:null, timer:null, progress:null
};
/* v3.24：面板内容增强——弹窗面板的示例数据（重放方案 / Mock 规则 / 编辑封包草稿）
 * 正式实现：方案由 ISenderSchemeStore 持久化；Mock 规则由本地 Mock 服务监听端口生效；
 * 编辑封包草稿提交前统一重算校验和（§13 改写校验），原始包始终保留在会话里。 */
const REPLAY_SCHEMES = [
  { name:'默认方案', loop:'单次', count:1, iMin:0, iMax:0, wait:false,
    pkts:['#1042 GET www.google.com/search?q=netlens', '#1039 GET api.weixin.qq.com/v1/sync', '#1041 QUIC 203.119.130.6:443'] },
  { name:'压测方案', loop:'循环', count:100, iMin:100, iMax:200, wait:false,
    pkts:['#1042 GET www.google.com/search?q=netlens', '#1039 GET api.weixin.qq.com/v1/sync', '#1040 POST api.dingtalk.com/rpc/msg', '#1043 POST api.weixin.qq.com/v1/upload', '#1041 QUIC 203.119.130.6:443'] },
  { name:'慢速回放', loop:'循环', count:0, iMin:1000, iMax:1000, wait:true,
    pkts:['#1042 GET www.google.com/search?q=netlens', '#1039 GET api.weixin.qq.com/v1/sync'] }
];
const MOCK_CFG = { port:8899, on:false };
const MOCK_RULES = [
  { id:1, name:'用户信息',     method:'GET',  path:'/api/user',  status:200, type:'application/json', delay:0,    on:true,  hits:12, body:'{"id":1,"name":"netlens"}' },
  { id:2, name:'下单失败分支', method:'POST', path:'/api/order', status:500, type:'application/json', delay:120,  on:true,  hits:3,  body:'{"code":5001,"msg":"mock failure"}' },
  { id:3, name:'慢接口',       method:'GET',  path:'/api/slow',  status:200, type:'application/json', delay:2000, on:false, hits:0,  body:'{"ok":true,"delay":2000}' }
];
const EDIT_CFG = { ttl:'64', win:'64240', payload:'hello netlens', status:'' };
/* 取值器 */
const VALUES = [
  { id:1, name:'会话令牌', kind:'packet', src:'#1042 偏移 8 长度 16', type:'string', result:'"a1b2c3d4e5f6a7b8"' },
  { id:2, name:'报文长度', kind:'simple', src:'128', type:'int', result:'128' },
  { id:3, name:'长度翻倍', kind:'expr', src:'{报文长度} * 2', type:'int', result:'256' },
  { id:4, name:'来源端口', kind:'packet', src:'#1041 偏移 0 长度 2', type:'int', result:'52341' },
  { id:5, name:'HTTP 方法', kind:'packet', src:'#1042 偏移 0 长度 4', type:'string', result:'"GET"' },
  { id:6, name:'取头 8 字节', kind:'simple', src:'45 00 04 B6 00 01 00 00', type:'hex', result:'45 00 04 B6 00 01 00 00' }
];
/* 比对 / 工具箱 / 日志 / 解码器 */
const COMPARE = { left:'45 00 04 B6 00 01 00 00 40 06 00 00 0A 00 02 0F', right:'45 00 04 B6 00 01 00 00 40 11 00 00 0A 00 02 0F', hideSame:true, rows:[], done:false, diff:0 };
const TOOL = { tab:'enc', input:'NetLens 抓包', upper:true, out:'', radix:'255', radixOut:'', ts:'2026-12-18 21:04:12', regex:'\\d+', regexText:'包 #1042 长度 1384 字节', pwdLen:16, pwd:'', extract:'token=abc123; sid=99', keyword:'sid' };
const LOGS = [
  ['21:04:12.015','I','CAP','采集启动 · WinDivert NETWORK 层 · 12 万 pps'],
  ['21:04:12.040','W','ATR','#1038 迟到 +18ms：水位归并后追加尾部，序号不重排'],
  ['21:04:12.102','I','MOD','Rules 模块加载完成（intercept=2, modifier=2）'],
  ['21:04:12.180','I','SVC','ModificationService 应用 1 处替换（#1040 header）'],
  ['21:04:12.240','I','SVC','Filtering 编译过滤器 p95 0.8ms'],
  ['21:04:12.515','W','ATR','#1044 未归属：mDNS 组播无进程证据，150ms 后按序释放'],
  ['21:04:12.601','I','WKS','面板切换 detail → packet（已加载，48ms）'],
  ['21:04:12.703','W','API','本地 API 默认关闭：开启需 token 且仅回环地址'],
  ['21:04:12.811','I','SVC','Storage 批量提交 240 包（append-only，UNIQUE(session,seq)）'],
  ['21:04:13.002','W','HOK','WebHook 未启用：拦截/修改/回复/取值规则保持生效'],
  ['21:04:13.104','E','FWD','转发目标 5xx：按策略丢弃并计数（队列未阻塞抓包）'],
  ['21:04:13.220','I','TLB','工具箱编码转换 1 次（结果不写日志内容）'],
  /* v3.18：日志扩量（同一批采集内的连续事件，覆盖采集 / 归属 / 规则 / 存储 / 面板 / 转发） */
  ['21:04:13.336','I','CAP','缓冲水位 28% · 已捕获 1 024 包 · 丢包 0'],
  ['21:04:13.402','I','ATR','归属快路径命中 986 次 · 慢路径 38 次（p95 1.9 ms）'],
  ['21:04:13.518','W','ATR','12 个包暂未归属：等待进程证据链（150 ms 内二次判定）'],
  ['21:04:13.640','I','MOD','规则热更新 3 条（intercept=2, modifier=2, responder=1）'],
  ['21:04:13.744','I','SVC','ModificationService 校验通过 4 处替换（重算 TCP/IP 校验和）'],
  ['21:04:13.860','W','SVC','Response 改写跳过：跨主机，按只读原样转发（§13.6）'],
  ['21:04:13.975','I','WKS','功能坞切换到「通信会话」：聚合 199 条会话（42 ms）'],
  ['21:04:14.088','I','SVC','Storage flush 203 包 / 512 KB（pcapng，包含载荷）'],
  ['21:04:14.201','E','FWD','转发重试 1/3：目标超时 2 s，队列剩余 8'],
  ['21:04:14.318','I','API','本地 API 请求 /v1/packets?page=2（回环 + token 校验通过）'],
  ['21:04:14.430','W','HOK','WebHook 请求体超过 64 KB，按配置截断后投递'],
  ['21:04:14.545','I','TLB','解码器「Base64 解包」执行成功（输入 16 B → 输出 15 B）'],
  ['21:04:14.660','I','SVC','会话保存：网卡 · 21:04 全量（2 048 包 / 3.9 MB）'],
  ['21:04:14.775','W','CAP','BPF 表达式含隐含 not 端口 443，已提示可能漏包'],
  ['21:04:14.888','I','ATR','未归属率 2.1% · Exact + High 97% · 迟到率 0.04%（达标）']
];
const DECODERS = [
  { id:1, name:'XOR 解码器', type:'字节变换', ver:'1.2.0', desc:'单字节异或，密钥可配' },
  { id:2, name:'Base64 解包', type:'文本编码', ver:'1.0.3', desc:'严格模式，失败返回原因' },
  { id:3, name:'Hex 视图', type:'字节编码', ver:'1.1.0', desc:'大小写与分组可配' },
  { id:4, name:'Protobuf 轻解析', type:'结构解析', ver:'0.9.1', desc:'无 .proto 时按 wire type 展开' },
  { id:5, name:'AES-GCM 解密', type:'加密', ver:'1.0.0', desc:'需显式提供密钥（B5）' },
  { id:6, name:'URL 解码', type:'文本编码', ver:'1.0.4', desc:'百分号编码与 + 号两种口径' },
  { id:7, name:'gzip / deflate', type:'压缩', ver:'1.2.1', desc:'按魔数自动识别，失败给出原因' },
  { id:8, name:'MQTT 定长头', type:'结构解析', ver:'0.8.0', desc:'仅解析报文类型与剩余长度' }
];
const DEC_TEST = { id:2, input:'TmV0TGVucyB2My4w', out:'', dir:'decode' };
/* 捕获配置 / 代理 / 二级代理 / 本地服务 */
const CAP_CFG = { tcp:true, udp:true, http:true, https:true, ws:true, scope:'all', forceTcp:false, defaultMode:'nic' };
const PROXY_CFG = { socks5:'0.0.0.0:8880', http:'0.0.0.0:3128', upstream:false, upstreamAddr:'127.0.0.1:1080', bypass:'127.0.0.1;<local>' };
const API_CFG = { port:7777, loopback:true, hasToken:false, reqs:0 };
const WEBHOOK_CFG = { url:'http://127.0.0.1:9000/hook', req:true, res:false };
const FWD_CFG = { conc:4, queue:10000, target:'https://collect.example.com/ingest', dropped:0 };
const MCP_CFG = { port:7778 };
/* v3.3：会话 = 某条抓包通道内的一段独立记录（§30）。每条会话自带包数组与通道归属：
 *  - active 会话可采集/清空；closed、dirty 为历史会话，只读（不能启停/清空/改包）
 *  - 切换会话 = 切换通道 + 换数据，其他通道的采集与数据完全不受影响
 *  - 正式实现 ISessionStore / SessionService（§27.2），此处为原型内存版 */
const APP_SEED = SEED_PACKETS.filter(p => ['chrome', 'wechat', 'dingtalk', 'terminal'].indexOf(p.app) >= 0);
const SESSIONS = [
  { id:1, name:'网卡 · 21:04 全量',    started:'21:04', mode:'nic', status:'active', size:1843200, packs:clonePacks(SEED_PACKETS) },
  { id:2, name:'微信 upload 排查',      started:'20:12', mode:'app', status:'active', size:912000,  packs:clonePacks(APP_SEED) },
  { id:5, name:'Web · 登录排查',        started:'21:10', mode:'web', status:'active', size:421000,  packs:clonePacks(WEB_SEED) },
  { id:3, name:'API 回归 · v1.7',       started:'19:03', mode:'web', status:'closed', size:3011200, packs:clonePacks(WEB_SEED.slice(0, 4)) },
  { id:4, name:'崩溃复现（未保存）',    started:'18:40', mode:'nic', status:'dirty',  size:190000,  packs:clonePacks(SEED_PACKETS.slice(0, 4)) }
];
/* v3.22：各活动会话的初始演示数据快照（启动时克隆一份；演示控制条「重置会话」用它恢复本会话，
 * 不影响其他通道与历史会话。正式实现没有这份快照：会话来自存储，重置 = 回到已保存的初始记录） */
const SESSION_BASE = {};
SESSIONS.forEach(s => { SESSION_BASE[s.id] = { packs: clonePacks(s.packs), size: s.size }; });
/* 通道运行态：采集开关 / 筛选 / 当前会话。state 只是「当前通道」的镜像，
 * 切走前 saveChannel() 回写、切回来 loadChannel() 还原，所以三条通道状态互不干扰 */
const CHANNELS = {
  nic: { capturing:true,  sessionId:1, filter:{ dir:'all', proto:'all', method:'all', status:'all' } },
  app: { capturing:false, sessionId:2, filter:{ dir:'all', proto:'all', method:'all', status:'all' } },
  web: { capturing:true,  sessionId:5, filter:{ dir:'all', proto:'all', method:'all', status:'all' } }
};
function channelSessions(mode){ return SESSIONS.filter(s => s.mode === mode); }
function activeSessionOf(mode){
  const c = CHANNELS[mode];
  return SESSIONS.find(s => s.id === (c && c.sessionId)) || channelSessions(mode)[0] || SESSIONS[0];
}
/* 历史会话只读：写操作（启停/清空/重启/改包）统一在动作入口拦一次 */
function readonlySession(){ return curSession().status !== 'active'; }
function saveChannel(){
  const c = CHANNELS[state.captureMode];
  if (!c) return;
  /* 历史会话只读：视图上的「已停止」不是通道真实状态，不能回写覆盖（否则切走再回来会误判为停采） */
  if (!readonlySession()) c.capturing = state.capturing;
  c.filter = state.filter;
  c.sessionId = state.sessionId;
}
/* 切换通道/会话：只换视图指向，不停止也不清空任何通道 */
function loadChannel(mode, sessionId){
  if (!CHANNELS[mode]) return;
  saveChannel();
  state.captureMode = mode;
  CAP_CFG.defaultMode = mode;
  if (sessionId) CHANNELS[mode].sessionId = sessionId;
  const s = activeSessionOf(mode);
  CHANNELS[mode].sessionId = s.id;
  state.sessionId = s.id;
  state.filter = CHANNELS[mode].filter;
  state.capturing = CHANNELS[mode].capturing && s.status === 'active';
  PACKETS = s.packs;
  state.batchSel = [];
  state.menu.open = false;          /* 换通道后旧包已不在当前集合：关闭浮层，避免指向失效 */
  state.binv.open = false;
  state.detailId = s.packs.length ? s.packs[0].seq : null;
  state.detailOpen = META[state.platform].desktop && s.packs.length > 0;
}
/* 启动时的默认通道（会话 1 / 网卡）——与 state 初始值一致，避免首帧不一致 */
PACKETS = activeSessionOf('nic').packs;

const STORAGE_CFG = { dir:'%LOCALAPPDATA%\\NetLens\\sessions', autoSave:true, maxSize:2048, fmt:'pcapng', includePayload:true };
const PRIVACY_CFG = { redactTokens:true, maskHeaders:false, revealWatermark:true, telemetry:'off', crashReport:true };
const APPEAR_CFG = { theme:'跟随系统', density:'标准', zebra:true, animations:true };
const CFG_TABS = [
  ['capture','捕获与解析'], ['proxy','代理与上游'], ['service','本地服务'], ['storage','存储与导出'],
  ['privacy','隐私与安全'], ['appear','外观与交互'], ['keys','快捷键'], ['about','关于']
];
/* 统计序列（确定性伪随机；正式实现由 TrafficStatsService 聚合真实计数） */
const STATS_SERIES = (function(){
  const mk = seed => { const r = mulberry32(seed); return Array.from({ length:24 }, (_, i) => Math.round(18 + r() * 62 + (i < 3 ? 40 : 0))); };
  return { '1s':mk(101),'5s':mk(202),'30s':mk(303),'1m':mk(404) };
})();
/* 字段路径 → 状态根（data-field 通用写回；无 React，靠重渲染） */
const FIELD_ROOTS = { sender:SENDER, http:HTTP_SENDER, tool:TOOL, compare:COMPARE, api:API_CFG, mcp:MCP_CFG, webhook:WEBHOOK_CFG, fwd:FWD_CFG, decTest:DEC_TEST, cap:CAP_CFG, proxy:PROXY_CFG,
  services:state.services, storage:STORAGE_CFG, privacy:PRIVACY_CFG, appear:APPEAR_CFG, nic:NIC_CFG, edit:EDIT_CFG, mock:MOCK_CFG };
/* 配置中心「恢复默认」基线：启动时快照，避免恢复逻辑硬编码第二份默认值 */
const CFG_DEFAULTS = JSON.parse(JSON.stringify({ cap:CAP_CFG, proxy:PROXY_CFG, storage:STORAGE_CFG, privacy:PRIVACY_CFG, appear:APPEAR_CFG }));

/* 列表筛选（快捷筛选编译为同一过滤条件；只影响显示，不改序号） */
