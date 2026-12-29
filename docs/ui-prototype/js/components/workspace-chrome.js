/* 工作台骨架：面板体、功能坞、主工具栏、会话条、筛选栏、采集控制
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function renderPanelBody(id){
  const def = PANEL_BY_ID[id];
  if (!def) return '<p class="dp-hint">面板不存在（WKS-2002）。</p>';
  if (!META[state.platform].desktop && !def.mobile){
    return '<h4 class="dp-title">' + esc(def.title) + '</h4><div class="note-strip">该面板在移动端不可用（无本机发送/代理通道）：显示原因而不是空白，桌面端可完整使用（W5）。</div>';
  }
  const fn = PANEL_BODY[def.body || def.id];
  if (fn) return fn();
  if (PANEL_SPECS[id]) return specPanel(def);       /* v3.6：声明式面板 */
  return '<p class="dp-hint">面板未实现（WKS-2002）。</p>';
}
function renderDock(drawer){
  const active = PANEL_BY_ID[state.dockPanel] && panelVisible(PANEL_BY_ID[state.dockPanel]) ? state.dockPanel : 'detail';
  const def = PANEL_BY_ID[active];
  const list = channelPanels();                   /* v3.6：脚标只数当前通道的面板 */
  const total = list.length;
  const idx = list.findIndex(p => p.id === active) + 1;
  /* v3.12：功能坞顶部加一排带图标的页签（对齐 Fatbeans 右侧页签行），窄时横向滑动；网卡页作为可收起抽屉出现 */
  const tabs = '<div class="dock-tabs" data-scroll="docktabs" role="tablist" aria-label="工具面板">'
    + list.map(d => '<button class="dt ' + (d.id === active ? 'on' : '') + '" role="tab" aria-selected="' + (d.id === active) + '" data-act="panel" data-value="' + d.id + '" title="' + esc(d.title) + ' · ' + esc(GROUP_NAME[d.group] || d.group) + '">' + ic(d.icon, 13) + '</button>').join('')
    + '</div>';
  return '<aside class="dock' + (drawer ? ' dock-drawer' : '') + '">'
    + tabs
    + '<div class="dock-head">' + ic(def.icon, 13) + '<b>' + esc(def.title) + '</b>'
    + '<span class="tag">' + esc(GROUP_NAME[def.group] || def.group) + '</span>'
    + (drawer ? '<button class="icon-btn" data-act="dock-close" aria-label="收起功能坞" title="收起功能坞">' + ic('x', 13) + '</button>' : '')
    + '</div>'
    + '<div class="dock-body" data-scroll="dock">' + renderPanelBody(active) + '</div>'
    + '<div class="dock-foot">' + ic('cube', 11)
    + '<span>' + idx + ' / ' + total + ' · ' + MODE_LABEL[state.captureMode] + '通道 · ' + esc((FAMILY_BY_ID[curProtoFamily()] || {}).name || '') + '</span>'
    + '<span style="margin-left:auto">' + (state.capturing ? '采集运行中' : '采集已停止') + '</span></div>'
    + '</aside>';
}

/* —— 主工具栏 / 筛选栏 / 列表页签 / 状态栏服务开关 —— */
/* v3.5：工具菜单——原左栏 23 个面板收进「检查 / 分析 / 改写 / 发送 / 服务 / 工具」二级菜单；
 * 点开选一项即把该面板放进右侧功能坞，当前通道不可用的项按 panelVisible 自动不出现。 */
function renderToolMenus(){
  const cur = PANEL_BY_ID[state.dockPanel];
  return '<span class="tool-menus">' + PANEL_GROUPS.map(([g, label]) => {
    const arr = PANEL_DEFS.filter(d => d.group === g && panelVisible(d));
    if (!arr.length) return '';
    const open = state.menuGroup === g;
    return '<span class="pmenu">'
      + '<button class="tool ' + (open || (cur && cur.group === g) ? 'on' : '') + '" data-act="pmenu" data-value="' + g + '" aria-expanded="' + open + '">'
      + label + ic('chevron', 10) + '</button>'
      + (open ? '<div class="pmenu-pop" role="menu">'
          + arr.map(d => '<button class="pmenu-item ' + (state.dockPanel === d.id ? 'on' : '') + '" role="menuitem" data-act="panel" data-value="' + d.id + '">'
            + ic(d.icon, 12) + '<span>' + esc(d.title) + '</span></button>').join('')
          + '</div>' : '')
      + '</span>';
  }).join('') + '</span>';
}

/* 主工具栏（v3.12 按参考软件分化）：
 *  - 网卡（easytshark）：开始抓包 / 停止抓包（采集时蓝底主按钮）/ 分析文件 / 保存 / 配置 F4 / 捕获过滤… / HTTP 断点；
 *  - 应用 / Web（FatbeansCreater）：配置 F4 / 目标进程 / 启动 F5 / 挂机 / 停止 F6 / 重新开始 F7 / 清空 / HTTP 断点 +
 *    快捷工具（工具箱 / 取值器 / 重定向 / 封包比对 / 日志 / AI-MCP / API / WebHook）→ 点开即切右侧功能坞面板。 */
function renderToolbar(){
  const on = state.capturing;
  const ro = readonlySession();          /* v3.3：历史会话只读，启停/清空/重启一律禁用 */
  const bp = state.breakpoint || 'off';
  const bpLabel = bp === 'off' ? 'HTTP断点：关' : bp === 'all' ? '断点：全部' : '断点：HTTP';
  const roTip = ro ? '（历史会话只读：请新建会话）' : '';
  const mode = state.captureMode;
  const startBtn = '<button class="tool ' + (on ? '' : 'primary') + '" data-act="capture-start" title="启动本通道采集 F5' + roTip + '" ' + (on || ro ? 'disabled' : '') + '>' + ic('play', 12) + (mode === 'nic' ? '开始抓包' : '启动') + '</button>';
  const stopBtn = '<button class="tool ' + (on && !ro ? 'primary' : '') + '" data-act="capture-stop" title="停止本通道采集 F6' + roTip + '" ' + (on && !ro ? '' : 'disabled') + '>' + ic('stop', 12) + (mode === 'nic' ? '停止抓包' : '停止') + '</button>';
  if (mode === 'nic'){
    return '<div class="toolbar">'
      + startBtn + stopBtn
      + '<span class="tool-sep"></span>'
      + '<button class="tool" data-act="toast" data-msg="原型示意：分析文件（打开 pcap / pcapng 会话，离线解析）">' + ic('menu', 12) + '分析文件</button>'
      + '<button class="tool" data-act="sess-save" title="保存当前会话">' + ic('check', 12) + '保存</button>'
      + '<span class="tool-sep"></span>'
      + '<button class="tool" data-act="open-dialog" data-dialog="config">' + ic('gear', 12) + '配置 F4</button>'
      + '<button class="tool" data-act="open-dialog" data-dialog="nic">' + ic('sliders', 12) + '捕获过滤…</button>'
      + '<button class="tool ' + (bp === 'off' ? '' : 'on') + '" data-act="breakpoint">' + ic('sliders', 12) + bpLabel + '</button>'
      + '<span class="tool-right">已捕获 <b class="num">' + PACKETS.length + '</b> · 已显示 <b class="num">' + workPkts().length + '</b></span>'
      + '</div>';
  }
  /* 应用 / Web：目标进程（应用页可折叠左侧列表；Web 页显示代理监听） */
  const targetBtn = mode === 'app'
    ? '<button class="tool" data-act="toggle-picker" title="' + (state.pickerCollapsed ? '展开左侧目标应用列表' : '收起左侧目标应用列表') + '">' + ic('apps', 12) + '目标进程 ' + state.selectedApps.length + '</button>'
    : '<button class="tool" data-act="open-dialog" data-dialog="proxy" title="代理监听与上游设置">' + ic('share', 12) + '代理 ' + esc(WEB_CFG.listen) + '</button>';
  const quickIds = mode === 'app'
    ? ['toolbox','values','redirect','compare','log','mcp']
    : ['toolbox','webvalues','webrdr','webcompare','log','webws'];
  const quickNames = { toolbox:'工具箱', values:'取值器', redirect:'重定向', compare:'封包比对', log:'日志', mcp:'AI-MCP', api:'API', webhook:'WebHook', webvalues:'取值器', webrdr:'重定向', webcompare:'请求比对', webws:'WS/SSE' };
  const quick = quickIds.map(id => {
    const d = PANEL_BY_ID[id];
    if (!d || !panelVisible(d)) return '';
    return '<button class="tool ' + (state.dockPanel === id ? 'on' : '') + '" data-act="panel" data-value="' + id + '" title="' + esc(d.title) + '">' + ic(d.icon, 12) + esc(quickNames[id] || d.title) + '</button>';
  }).join('');
  return '<div class="toolbar">'
    + '<button class="tool" data-act="open-dialog" data-dialog="config">' + ic('gear', 12) + '配置 F4</button>'
    + targetBtn
    + startBtn + stopBtn
    + '<button class="tool" data-act="capture-pause" title="挂机：暂停采集，会话与已捕获包保持" ' + (on && !ro ? '' : 'disabled') + '>' + ic('pulse', 12) + '挂机</button>'
    + '<button class="tool" data-act="capture-restart" title="重新开始：仅清空本通道当前会话（F7）" ' + (ro ? 'disabled' : '') + '>' + ic('pulse', 12) + '重开</button>'
    + '<button class="tool" data-act="capture-clear" title="清空本通道当前会话的包' + roTip + '" ' + (ro ? 'disabled' : '') + '>' + ic('x', 12) + '清空</button>'
    + '<button class="tool ' + (bp === 'off' ? '' : 'on') + '" data-act="breakpoint" title="HTTP 断点（' + bp + '）">' + ic('sliders', 12) + (bp === 'off' ? '断点' : bp === 'all' ? '断点·全部' : '断点·HTTP') + '</button>'
    + '<span class="tool-sep"></span>'
    + quick
    + '</div>';
}
/* v3.5：菜单栏——原左栏面板改为一排二级菜单（只列当前通道可用的面板），右侧放捕获数量上限 */
/* 六分组命名与工具集参考（v3.6）：网卡 = Wireshark / easytshark；应用 = FatbeansCreater；Web = Reqable + Fatbeans */
const PANEL_REF = { nic:'Wireshark / easytshark', app:'FatbeansCreater', web:'Reqable + Fatbeans' };
function renderMenuBar(){
  return '<div class="menubar">'
    + '<span class="pmenu-cap">' + MODE_LABEL[state.captureMode] + '工具 · 参考 ' + PANEL_REF[state.captureMode] + '</span>'
    + renderToolMenus()
    + '<label class="tool-sel" title="捕获数量上限：仅 UI 显示上限，不改采集语义">捕获数量：'
    + '<select class="inp" style="height:22px;width:88px;border:0;background:transparent" data-field="captureLimit" aria-label="捕获数量">'
    + [0,500,1000,10000].map(n => '<option value="' + n + '" ' + ((state.captureLimit || 0) === n ? 'selected' : '') + '>' + (n ? n + ' 条' : '无限制') + '</option>').join('')
    + '</select></label>'
    + '</div>';
}
/* v3.1：会话条（当前会话身份 + 切换/新建/保存/导出）；v3.3 会话绑定通道，只读态显式标注 */
function renderSessBar(){
  const s = curSession();
  const st = SESS_STATUS[s.status] || SESS_STATUS.closed;
  const ro = s.status !== 'active';
  return '<div class="sessbar">'
    + '<span class="ss-dot ' + (state.capturing ? 'on' : '') + '"></span>'
    + '<b class="ss-name" title="' + esc(s.name) + '">' + esc(s.name) + '</b>'
    + '<span class="tag" style="height:18px;font-size:9.5px">' + MODE_LABEL[s.mode] + '通道</span>'
    + '<span class="tag" style="height:18px;font-size:9.5px">' + st.label + '</span>'
    + (ro ? '<span class="tag" style="height:18px;font-size:9.5px">只读</span>' : '')
    + '<span>开始 ' + esc(s.started) + ' · ' + s.packs.length.toLocaleString('en-US') + ' 包 · ' + fmtSize(s.size) + ' · ' + (state.capturing ? '采集中' : '已停止') + ' · ' + esc(captureTargetText()) + '</span>'
    + '<span class="ss-actions">'
    + '<button class="sbtn" data-act="open-dialog" data-dialog="sessions">' + ic('clock', 12) + '切换</button>'
    + '<button class="sbtn" data-act="sess-new">' + ic('plus', 12) + '新建</button>'
    + '<button class="sbtn" data-act="sess-save">' + ic('check', 12) + '保存</button>'
    + '<button class="sbtn" data-act="sess-export">' + ic('share', 12) + '导出</button>'
    + '</span></div>';
}
/* v3.12：快捷筛选行（对齐 FatbeansCreater 工具栏下方的快捷筛选）——
 * 全部 / 发送 / 接收 / TCP / UDP / HTTP / HTTPS / WS·WSS / GET / POST / 正常放行 / 已拦截 / 已修改 / 已发送 / 重定向 / 已转发；
 * 全部与清空等价（只改显示，不改序号、不丢包）；重定向 / 已转发为占位项（原型无对应状态数据）。 */
function renderFilterbar(){
  const f = state.filter;
  const count = fn => PACKETS.filter(fn).length;
  const chip = (key, value, label, n) => '<button class="fchip ' + (f[key] === value ? 'on' : '') + '" data-act="filter" data-key="' + key + '" data-value="' + value + '">' + label + (n != null ? '<span class="n">' + n + '</span>' : '') + '</button>';
  const anyOn = f.dir !== 'all' || f.proto !== 'all' || f.method !== 'all' || f.status !== 'all';
  return '<div class="filterbar fb-quick">'
    + '<button class="fchip fb-all ' + (!anyOn ? 'on' : '') + '" data-act="filter-clear">全部</button>'
    + chip('dir','out','发送', count(p => p.dir === 'out')) + chip('dir','in','接收', count(p => p.dir === 'in'))
    + '<span class="fsep"></span>'
    + chip('proto','TCP','TCP', count(p => /TCP|TLS|SSH/.test(p.stack))) + chip('proto','UDP','UDP', count(p => /UDP/.test(p.stack)))
    + chip('proto','HTTP','HTTP', count(p => p.method !== '—'))
    + chip('proto','HTTPS','HTTPS', count(p => /HTTPS|TLS|SSL/i.test(p.proto + ' ' + p.stack + ' ' + p.url)))
    + chip('proto','WS','WS/WSS', count(p => /WebSocket|WSS|\bWS\b/i.test(p.proto + ' ' + p.stack + ' ' + p.url)))
    + '<span class="fsep"></span>'
    + chip('method','GET','GET', count(p => p.method === 'GET')) + chip('method','POST','POST', count(p => p.method === 'POST'))
    + '<span class="fsep"></span>'
    + chip('status','pass','正常放行', count(p => p.status === 'pass')) + chip('status','blocked','已拦截', count(p => p.status === 'blocked'))
    + chip('status','modified','已修改', count(p => p.status === 'modified')) + chip('status','sent','已发送', count(p => p.status === 'sent'))
    + '<button class="fchip off" data-act="toast" data-msg="原型示意：重定向命中筛选（规则在「重定向」面板）">重定向</button>'
    + '<button class="fchip off" data-act="toast" data-msg="原型示意：已转发筛选（规则在「转发器」面板）">已转发</button>'
    + '</div>';
}

/* —— 工具栏命令与各面板动作（对应 §26.4；原型内仅改 state 并重渲染） —— */
function nextSeq(){ return PACKETS.reduce((m, p) => Math.max(m, p.seq), 1040) + 1; }
function newPacket(o){
  const seq = nextSeq();
  return {
    seq, time:'21:05:' + String(seq % 60).padStart(2, '0') + '.100', app:o.app || 'chrome',
    proto:o.proto || 'TLS 1.3', stack:'TCP → ' + (o.proto || 'TLS 1.3'),
    src:'10.0.2.15:52' + String(seq % 900 + 100).padStart(3, '0'), dst:o.dst || '142.250.72.14:443',
    len:320 + (seq % 500), owner:'exact', late:false,
    method:o.method || 'GET', url:o.url || 'www.google.com/gen_204', dir:'out', status:o.status || 'sent'
  };
}
/* v3.3：重新开始只作用于「当前通道的当前会话」，其余通道不重排、不清空 */
function restartCapture(){
  if (readonlySession()){ toast('历史会话只读：请先新建会话再重新开始'); return; }
  const src = state.captureMode === 'web' ? WEB_SEED : state.captureMode === 'app' ? APP_SEED : SEED_PACKETS;
  const seeds = clonePacks(src.slice(0, 3));
  seeds.forEach(p => { p.status = 'pass'; p.late = false; });
  PACKETS.length = 0;
  PACKETS.push.apply(PACKETS, seeds);
  state.batchSel = [];
  state.detailId = seeds[0] ? seeds[0].seq : null;
  state.detailOpen = !!seeds[0];
  state.capturing = true;
  CHANNELS[state.captureMode].capturing = true;
  render();
  toast('已重新开始' + MODE_LABEL[state.captureMode] + '通道：只清空本通道当前会话，其他通道数据保留');
}
