/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 全局 state、上下文菜单形态、字节备注、令牌变量映射
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* 各端上下文菜单/字节查看器形态（供右侧“设计规范”面板展示，与 §24.3 对齐） */
const CTX = {
  windows: { trigger:'右键 · Menu 键 · Shift+F10 · 平板长按', menu:'Fluent MenuFlyout · 圆角 8 · 项高 30 · 快捷键右对齐', bin:'模态对话框 720×540 · 三栏（偏移 / Hex / 文本）· 每字节 2 位+空格 · 16 字节/行 · Cascadia Mono 12' },
  linux:   { trigger:'右键 · F10 · 触屏长按', menu:'Adwaita popover · 圆角 12 · 项高 32 · 1 px 描边 · 焦点环 2 px', bin:'对话框/侧栏面板 · 三栏（含文本表头）· 每字节 2 位+空格 · 16 字节/行 · DejaVu Sans Mono 12' },
  macos:   { trigger:'右键 · Ctrl+Click · 双指轻点 · Ctrl+F2', menu:'vibrancy 材质菜单 · 圆角 6 · 项高 24 · 主项无图标 · ⌘⇧B 符号', bin:'独立面板/窗口 · 三栏（含文本表头）· 每字节 2 位+空格 · 16 字节/行 · SF Mono 12' },
  android: { trigger:'长按 500 ms（底部动作表）· 外接鼠标右键 PopupMenu', menu:'Material 3 ModalBottomSheet · 顶部圆角 28 · 项高 56 · 危险项 error 色', bin:'全屏 Sheet · 8 字节/行 · 每字节 2 位+空格 · 保留文本表头 · 底部选区动作条 · Roboto Mono 11' },
  ios:     { trigger:'长按 500 ms（预览 + 菜单）· ⋯ 按钮', menu:'SwiftUI contextMenu · 圆角 12 模糊 · 项高 44 pt · destructive 红', bin:'全屏 Sheet · 大标题 + 胶囊来源 · 8 字节/行 · 每字节 2 位+空格 · 文本副行带“文本”表头 · SF Mono 11' },
  harmonyos:{ trigger:'长按 500 ms（响应式菜单/半模态）· ⋯ 按钮', menu:'bindContextMenu · 圆角 16 · 项高 48 vp', bin:'全屏/半模态 · 胶囊来源 · 8 字节/行 · 每字节 2 位+空格 · 保留文本表头 · HarmonyOS Sans 等宽 11' }
};

/* =========================================================================
 * 4. 状态
 * ========================================================================= */
/* v3.16：命令面板「最近使用」跨刷新保留（localStorage；file:// 或自检环境不可用时静默降级为会话内） */
const CMD_RECENT_KEY = 'netlens.cmdRecent.v1';
function loadCmdRecent(){
  try {
    if (typeof localStorage === 'undefined') return [];
    const raw = localStorage.getItem(CMD_RECENT_KEY);
    const arr = raw ? JSON.parse(raw) : [];
    return Array.isArray(arr) ? arr.filter(x => typeof x === 'string').slice(0, 5) : [];
  } catch (e) { return []; }
}
function saveCmdRecent(){
  try {
    if (typeof localStorage === 'undefined') return;
    localStorage.setItem(CMD_RECENT_KEY, JSON.stringify((state.cmdRecent || []).slice(0, 5)));
  } catch (e) { /* 存储不可用或超限：保持会话内最近使用 */ }
}
const state = {
  platform:'windows',
  page:'workspace',
  theme:'light',            // 解析后的主题（light | dark；themePref = system 时跟随系统）
  themePref:'light',         // v3.15：主题偏好 light | dark | system
  accent:'',                 // v3.15：强调色预设 id（'' = 平台默认；见 ACCENT_PRESETS）
  selectedApps:['chrome','wechat'],
  detailId:1042,
  detailOpen:true,      // 桌面：详情面板是否打开；移动：包详情底部抽屉是否打开
  appQuery:'',          // 应用选择器搜索词
  capturing:true,
  /* v2.9：上下文菜单（右键/长按） */
  menu:{ open:false, pktId:null, kind:'packet', x:0, y:0, trigger:'SecondaryClick', items:[], hl:-1 },
  /* v2.9：包二进制/文本查看器（Hex + 文本双栏）；v2.9.1：行号/字节标尺、查找、选区备注 */
  binv:{ open:false, pktId:null, source:'raw', bytesPerRow:16, upper:false, spaced:true, offsetBase:16, encoding:'auto', showRegions:true, selStart:null, selEnd:null, anchor:null,
    find:{ open:false, query:'', mode:'auto', hits:[], idx:-1, error:'', pattern:'' },
    notes:[], noteDraft:null },
  revealDecrypted:false, // 解密明文默认关闭（B5：显式开启 + 水印）
  /* v3.0：工作台（面板 / 筛选 / 列表页签 / 本地服务 / 对话框） */
  dockPanel:'detail',
  panelDialog:null,          // v3.23：当前以模态弹窗打开的复杂面板 id（承载面 dialog；与 dialog 互斥，见 §26.3.1）
  /* v3.24：面板内容增强——弹窗面板的选中项与运行态（原型内存，不跨刷新保留） */
  followFlow:null,           // 追踪流：选中的流 key（null = 默认取最忙的一条流）
  codegenLang:'curl',        // 代码生成：当前语言 curl | python | js | go
  codegenSeq:null,           // 代码生成：来源请求序号（null = 当前会话首条带方法的请求）
  replaySel:0,               // 批量重放：选中的方案下标
  replayRun:null,            // 批量重放：运行态 { running, sent, total, status }
  valueSel:null,             // v3.25：取值器：选中的值 id（null = 清单第一项）
  dpQuery:{},                // v3.26：双栏左清单过滤词（按面板 id；空 = 不过滤，不跨刷新保留）
  pktTab:'bytes',
  listTab:'packets',
  filter:{ dir:'all', proto:'all', method:'all', status:'all', app:'all' },
  breakpoint:'off',          // off | http | all
  captureLimit:0,            // 0 = 无限制（仅 UI 显示上限）
  batchSel:[],
  services:{ proxy:true, api:false, webhook:false, mcp:false, forwarder:false },
  dialog:null,               // capture | proxy | upstream | about | sessions | config | nic
  /* v3.1：会话与配置中心 */
  sessionId:1,
  cfgTab:'capture',
  cfgDirty:false,
  /* v3.3：三通道抓包（nic 网卡 / app 应用 / web 代理）+ 协议自适应
   * 这三项是「当前通道」的镜像，切换时由 saveChannel()/loadChannel() 存取（panel-data.js） */
  captureMode:'nic',
  /* v3.5：导航即通道——工作台 = 网卡、应用 = 应用、Web = Web；工具改由工具栏二级菜单选面板 */
  menuGroup:null,            // 当前展开的工具菜单分组（inspect/analyze/modify/...）
  appPicker:false,           // 应用页是否叠开应用选择器（选择器并入应用抓包页）
  nicId:'wlan',
  /* v3.10：网卡 / 应用改为左侧列表选择（目标条只留摘要与入口）；pickerCollapsed 控制列表折叠 */
  nicIds:['wlan'],           // 网卡多选（至少保留一张；主选 = 最后选中）
  pickerCollapsed:false,     // 左侧选择列表是否收起（目标条「隐藏列表 / 显示列表」）
  pickerQuery:'',            // 左侧应用列表搜索词
  /* v3.10：抓包列表表头可拖拽调列宽（按表键存像素宽，重渲染保持）；超宽时列表横向滚动 */
  colWidths:{},
  /* v3.12：网卡工作台对齐 easytshark（左侧分组导航 / 过滤表达式 / 分页 / 底部协议解析与字节面板）；
   * 应用与 Web 工作台对齐 FatbeansCreater（主工具栏 / 列表页签 / 快捷筛选行 / 底部列表筛选条） */
  nicQuery:'',               // 网卡过滤表达式（如 tcp.port == 443 / ip.addr == 10.0.2.15 / dns / arp）
  nicPage:1,                 // 网卡数据包表当前页（1 起；分页只影响显示，不改序号）
  nicPageSize:100,           // 每页条数（50 / 100 / 200）
  nicInspect:true,           // 网卡底部协议解析树 + Hex/ASCII 字节面板是否展开
  nicInspectPane:'hex',      // v3.22：底部面板右侧内容：hex（原始帧字节）| seq（当前流 TCP 序列表）
  dockOpen:false,            // 网卡页右侧功能坞抽屉是否展开（默认收起，菜单选面板时展开）
  /* v3.13：应用 / Web 工作台对齐网卡布局（左侧分类导航 / 过滤表达式 / 分页 / 底部请求详情）；
   * 系统进程选择对话框（获取系统进程：搜索 / 分组 / 多选 / 全选） */
  txnQuery:'',               // 应用 / Web 过滤表达式（如 method == POST / host contains api.weixin.qq.com / status == blocked）
  txnPage:1,                 // 应用 / Web 请求表当前页（1 起）
  txnPageSize:100,           // 每页条数（50 / 100 / 200）
  txnInspect:true,           // 应用 / Web 底部请求详情面板是否展开
  procQuery:'',              // 系统进程对话框搜索词
  procGroup:'all',           // 系统进程分组：all | app | background | system | selected
  procFetched:'',            // 最近一次获取系统进程的时间（HH:MM:SS，原型示意）
  /* v3.7：网卡工作台四视图（对齐 easytshark）——数据包 / 通信会话 / 统计分析 / 进程分析 */
  nicView:'packet',
  nicTab:'all',              // 当前视图的子标签（包类别 / 会话协议 / 统计维度）
  nicFlowFocus:null,         // 从数据包「查看会话」跳转时高亮的会话 key
  /* v3.8：应用 / Web 工作台视图（FatbeansCreater / Reqable 方向），按通道各存一份 */
  wsView:{ app:'req', web:'req' },
  wsTab:{ app:'all', web:'all' },
  wsFocus:null,              // 会话 / 域名行的选中高亮
  protoFocus:'auto',        // auto = 跟随选中包推断；否则手动锁定协议族
  toolGroup:'general',      // 工具箱：general 通用 或协议族 id
  protoTool:'',             // 当前协议工具 id
  protoToolOut:'',          // 工具输出文本
  endpointKind:'all',
  expertLevel:'all',
  statsPeriod:'1s', statsMode:'total', statsDim:'app', statsOn:true,
  logLevel:'all', logQuery:'', logPaused:false,
  mobilePanel:null,          // 移动端：当前打开的工具面板 id
  /* v3.9：微信与小程序工作台（§32）——独立页面四页签，不是第四条抓包通道 */
  wxTab:'flow',              // flow | packages | source | links
  wxConsent:false,           // 合规门控：未同意只显示授权页（§32.1）
  wxModuleEnabled:true,      // M23 模块门控：禁用时显示占位说明
  wxCapturePreset:'miniprogram',
  wxPkgId:'p1',
  wxFile:'app.js',
  wxSourceMode:'decoded',    // decoded | raw
  wxFlowId:3102,
  wxFlowKind:'all',
  wxDecodeView:'text',       // text | protobuf | xml | hex
  wxCompareOpen:false,
  wxCompareWith:'p2',
  wxIncludeUnchanged:false,
  wxStorageOpen:false,
  wxConfirmDelete:null,
  wxProfileOpen:false,
  wxProfileErrors:[],
  wxProfileOk:false,
  wxAppidErr:false,
  /* v3.14：命令面板（Ctrl/⌘+K 快速跳页 / 打开面板 / 执行常用动作） */
  cmdOpen:false,
  cmdQuery:'',
  cmdIndex:0,
  cmdRecent:loadCmdRecent(),  // v3.15：最近执行的命令（最多 5 条，命令面板「最近使用」分组）；v3.16：localStorage 跨刷新保留
  /* v3.17：标题栏窗口控件与移动端列表筛选（全部在原型内真实生效，不只是提示） */
  winMin:false,              // 最小化：窗口收成标题条，点「还原」恢复
  winMax:false,              // 最大化：窗口铺满舞台（再次点击还原）
  winClosed:false,           // 关闭：舞台显示「已关闭」占位，可重新打开
  mSearch:false,             // 移动端搜索条是否展开
  mQuery:'',                 // 移动端搜索词（序号 / 协议 / URL / 应用）
  mOwner:'all',              // 移动端归属筛选 all | owned（Exact+High） | unowned（Inferred+Unknown）
  mMore:false,               // 移动端「更多操作」动作表是否展开
  /* v3.21：快捷键改键（对齐 src UiShortcutMap / ConfigPage）+ 界面缩放（UiZoom） */
  rebind:null,               // 改键捕获中的命令 { id, label }；非 null 时模态拦截按键
  shortcutStatus:'',         // 配置中心「快捷键」卡片状态行（改键 / 恢复默认 / 拒绝原因）；空 = 显示汇总
  zoom:1                     // 界面缩放（0.8 / 0.9 / 1.0 / 1.1 / 1.25 / 1.5，Ctrl+= / Ctrl+- / Ctrl+0）
};
/* 选区备注存储（原型内存：键 = pktId:source；正式实现经 ManagePacketNotesUseCase → INoteStore） */
const BIN_NOTES = new Map();

/* =========================================================================
 * 5. 工具
 * ========================================================================= */
const TOKEN_VAR = {
  bg:'--tk-bg', surface:'--tk-surface', surfaceAlt:'--tk-surface-alt', card:'--tk-card', text:'--tk-text',
  muted:'--tk-muted', border:'--tk-border', divider:'--tk-divider', accent:'--tk-accent', accentFg:'--tk-accent-fg',
  accentSoft:'--tk-accent-soft', accentText:'--tk-accent-text', selected:'--tk-selected', header:'--tk-header',
  regionLink:'--tk-region-link', regionNetwork:'--tk-region-network', regionTransport:'--tk-region-transport',
  regionTls:'--tk-region-tls', regionApp:'--tk-region-app', regionPadding:'--tk-region-padding'
};
const STATUS_VAR = {
  okBg:'--st-ok-bg', okFg:'--st-ok-fg', hiBg:'--st-hi-bg', hiFg:'--st-hi-fg', infBg:'--st-inf-bg', infFg:'--st-inf-fg',
  unkBg:'--st-unk-bg', unkFg:'--st-unk-fg', badBg:'--st-bad-bg', badFg:'--st-bad-fg', lateBg:'--st-late-bg', lateFg:'--st-late-fg'
};


