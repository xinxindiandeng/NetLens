/* 桌面四屏渲染：标题栏、左栏、目标条、工作台、批量解码、详情、归属诊断、应用选择器
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 8. 桌面端渲染
 * ========================================================================= */
function renderTitlebar(){
  const p = state.platform;
  const capText = state.capturing ? '抓包中' : '已停止';
  if (p === 'windows'){
    return '<div class="titlebar">'
      + '<div class="tb-left"><span class="app-mark">N</span><span>NetLens</span><span class="tb-sub">' + esc(curSession().name) + ' · ' + capText + '</span></div>'
      + '<div class="tb-controls">'
      + '<button class="wc" data-act="toast" data-msg="原型示意：最小化窗口" aria-label="最小化">' + wcIcon('min') + '</button>'
      + '<button class="wc" data-act="toast" data-msg="原型示意：最大化窗口" aria-label="最大化">' + wcIcon('max') + '</button>'
      + '<button class="wc close" data-act="toast" data-msg="原型示意：关闭窗口" aria-label="关闭">' + wcIcon('x') + '</button>'
      + '</div></div>';
  }
  if (p === 'linux'){
    return '<div class="titlebar">'
      + '<div class="hb-left"><button class="icon-btn" data-act="toast" data-msg="原型示意：主菜单">' + ic('menu', 15) + '</button></div>'
      + '<div class="hb-title">' + esc(PAGE_NAME[state.page]) + ' — NetLens</div>'
      + '<div class="hb-right"><button class="hb-close" data-act="toast" data-msg="原型示意：关闭窗口" aria-label="关闭">' + ic('x', 11) + '</button></div>'
      + '</div>';
  }
  return '<div class="titlebar">'
    + '<div class="traffic"><span class="tl red"></span><span class="tl yellow"></span><span class="tl green"></span></div>'
    + '<div class="mac-title">NetLens — ' + esc(PAGE_NAME[state.page]) + '</div>'
    + '<div class="mac-right">'
    + '<button class="icon-btn" data-act="toast" data-msg="原型示意：搜索（Cmd+K）" aria-label="搜索">' + ic('search', 14) + '</button>'
    + '<button class="icon-btn" data-act="toast" data-msg="原型示意：分享 / 导出" aria-label="导出">' + ic('share', 14) + '</button>'
    + '</div></div>';
}

function renderSide(){
  /* v3.5：左侧导航只留三个抓包页（一页 = 一条通道）+ 诊断；面板改由工具栏二级菜单进入 */
  const items = [
    ['workspace', '抓包工作台', 'pulse', 'nic'],
    ['apps', '应用抓包', 'apps', 'app'],
    ['web', 'Web 抓包', 'share', 'web']
  ];
  const navItem = ([k, label, icon, mode]) => '<button class="side-item ' + (state.page === k ? 'on' : '') + '" data-act="page" data-value="' + k + '">'
    + ic(icon, 15) + '<span>' + label + '</span>'
    + '<span class="live ' + (CHANNELS[mode].capturing ? '' : 'off') + '" title="' + MODE_LABEL[mode] + '通道' + (CHANNELS[mode].capturing ? '采集中' : '已停止') + '"></span></button>';
  const sess = curSession();
  return '<aside class="side">'
    + '<div class="side-brand"><span class="app-mark">N</span>NetLens</div>'
    + '<div class="side-cap">抓包</div>'
    + '<nav class="side-nav">' + items.map(navItem).join('') + '</nav>'
    + '<div class="side-sep"></div>'
    + '<div class="side-cap">诊断</div>'
    + '<nav class="side-nav"><button class="side-item ' + (state.page === 'diag' ? 'on' : '') + '" data-act="page" data-value="diag">'
    + ic('diag', 15) + '<span>归属诊断</span></button></nav>'
    + '<div class="side-sep"></div>'
    + '<div class="side-cap">专项</div>'
    + '<nav class="side-nav"><button class="side-item ' + (state.page === 'wechat' ? 'on' : '') + '" data-act="page" data-value="wechat">'
    + ic('cube', 15) + '<span>微信与小程序</span>'
    + (!state.wxModuleEnabled ? '<span class="side-badge">关</span>' : (!state.wxConsent ? '<span class="side-badge">!</span>' : ''))
    + '</button></nav>'
    + '<div class="side-spacer"></div>'
    + '<button class="side-item" data-act="open-dialog" data-dialog="sessions">' + ic('clock', 15) + '<span>会话管理</span><span class="side-badge">' + SESSIONS.length + '</span></button>'
    + '<button class="side-item" data-act="open-dialog" data-dialog="config">' + ic('gear', 15) + '<span>配置中心</span></button>'
    + '<div class="side-foot"><span class="live ' + (state.capturing ? '' : 'off') + '"></span><span>' + (state.capturing ? '抓包中' : '已停止') + ' · ' + MODE_LABEL[state.captureMode] + '通道 · ' + esc(sess.name.length > 10 ? sess.name.slice(0, 10) + '…' : sess.name) + '</span></div>'
    + '</aside>';
}

/* v3.10：网卡 / 应用改为左侧列表选择——目标条只留「当前目标摘要 + 列表开关 + 入口」，
 * 原先横向堆叠的接口 / 应用 chips 移到左栏 .picker（可搜索、多选、已选置顶），
 * 目标一多不再挤成一行；Web 代理条保持原样（其他面板内容不动）。 */
function renderTargetBar(){
  if (state.captureMode === 'nic'){
    const picked = selectedNics();
    const main = picked.length === 0
      ? '未选网卡：在左侧列表点击选择'
      : picked.length === 1
        ? picked[0].name + ' · ' + (picked[0].ipv4 && picked[0].ipv4 !== '—' ? picked[0].ipv4 : picked[0].id)
        : '已选 ' + picked.length + ' 张：' + picked.map(x => x.name).join(' + ');
    return '<div class="targetbar">'
      + '<span class="tb-label">网卡</span>'
      + '<div class="tb-summary">'
      + '<span class="tb-main' + (picked.length ? '' : ' muted') + '" title="' + esc(main) + '">' + esc(main) + '</span>'
      + '<span class="tb-sub">' + NICS.length + ' 张网卡可选 · 混杂 <b>' + (NIC_CFG.promisc ? '开' : '关') + '</b> · BPF <b>' + esc(NIC_CFG.bpf || '无') + '</b></span>'
      + '</div>'
      + '<div class="tb-right">'
      + listToggleChip()
      + '<button class="chip add" data-act="open-dialog" data-dialog="nic">' + ic('gear', 12) + '<span>捕获过滤…</span></button>'
      + '</div></div>';
  }
  if (state.captureMode === 'web'){
    const dec = WEB_CFG.httpsDecrypt;
    return '<div class="targetbar">'
      + '<span class="tb-label">Web 代理</span>'
      + '<div class="tb-chips">'
      + '<span class="chip on">' + ic('share', 11) + '<span>' + esc(WEB_CFG.listen) + '</span></span>'
      + '<button class="chip ' + (dec ? 'on' : '') + '" data-act="web-toggle" data-value="https" title="HTTPS 解密（MITM）：需 CA 已安装并信任">'
      + ic(dec ? 'check' : 'x', 11) + '<span>HTTPS 解密 ' + (dec ? '开' : '关') + '</span></button>'
      + '<button class="chip" data-act="toast" data-msg="CA 证书：' + esc(WEB_CFG.ca) + '；系统级信任需手动确认（§23）">' + ic('gear', 12) + '<span>CA ' + esc(WEB_CFG.ca) + '</span></button>'
      + '<button class="chip add" data-act="open-dialog" data-dialog="proxy">' + ic('gear', 12) + '<span>代理设置…</span></button></div>'
      + '<div class="tb-right">'
      + '<span class="tb-stat">上游 <b>' + (PROXY_CFG.upstream ? esc(PROXY_CFG.upstreamAddr) : '直连') + '</b> · 作用域 <b>' + esc(WEB_CFG.scope) + '</b></span>'
      + '</div></div>';
  }
  const sel = state.selectedApps.map(id => APP_BY_ID[id]).filter(Boolean);
  const names = sel.map(a => a.name);
  const listText = names.slice(0, 4).join('、') + (names.length > 4 ? ' 等' : '');
  const active = state.capturing && state.captureMode === 'app';
  const main = active
    ? (sel.length ? '抓包中 · 目标 ' + sel.length + ' 个：' + listText : '抓包中 · 等待首个目标…')
    : (sel.length ? '已选 ' + sel.length + ' 个：' + listText : '未选择目标应用：在左侧列表点击应用，或「选择应用…」多选');
  const running = APPS.filter(a => a.group === 'running').length;
  return '<div class="targetbar">'
    + '<span class="tb-label">目标应用</span>'
    + '<div class="tb-summary">'
    + '<span class="tb-main' + (sel.length ? '' : ' muted') + '" title="' + esc(main) + '">' + esc(main) + '</span>'
    + '<span class="tb-sub">运行中应用 ' + running + ' 个 · 精确归属 <b>86%</b> · 未归属 <b>2.1%</b></span>'
    + '</div>'
    + '<div class="tb-right">'
    + listToggleChip()
    + '<button class="chip add" data-act="open-picker">' + ic('plus', 12) + '<span>选择应用…</span></button>'
    + '</div></div>';
}
/* 目标条上的列表折叠开关（对应实现 MainWindow.ListToggleChip） */
function listToggleChip(){
  return '<button class="chip" data-act="toggle-picker" title="' + (state.pickerCollapsed ? '展开左侧选择列表' : '收起左侧选择列表，让抓包列表更宽') + '">'
    + ic('sliders', 11) + '<span>' + (state.pickerCollapsed ? '显示列表' : '隐藏列表') + '</span></button>';
}
/* v3.10：网卡 / 应用左侧选择列表（列表选择替代横向 chips；右侧工作台与功能坞不变） */
function pickerHeader(title, countText){
  return '<div class="picker-head"><span class="picker-title">' + esc(title) + '</span>'
    + '<span class="picker-count">' + esc(countText) + '</span>'
    + '<button class="picker-refresh" data-act="picker-refresh">刷新</button></div>';
}
function renderPicker(){
  if (state.page === 'workspace') return renderNicPicker();
  if (state.page === 'apps') return renderAppPicker();
  return '';
}
function renderNicPicker(){
  const picked = selectedNics();
  const capturing = state.capturing && state.captureMode === 'nic';
  const hint = capturing ? '抓包中：点击切换采集网卡（热增删，至少保留 1 张）' : '点击选择 / 取消；可多选，多张网卡按多源归并采集';
  const rows = NICS.map(n => {
    const on = picked.some(x => x.id === n.id);
    const sub = n.ipv4 && n.ipv4 !== '—'
      ? n.ipv4 + (n.mac && n.mac !== '—' ? ' · ' + n.mac : '')
      : (n.desc || n.id);
    const tag = on && picked.length > 1 && picked[picked.length - 1].id === n.id
      ? '<span class="picker-tag">主选</span>'
      : (!n.up ? '<span class="picker-tag off">离线</span>' : '');
    return '<button class="picker-row ' + (on ? 'on' : '') + '" data-act="nic-pick" data-id="' + esc(n.id) + '" title="' + esc(n.name + ' · ' + n.desc) + '" aria-pressed="' + on + '">'
      + '<span class="picker-mark">' + (on ? '☑' : '☐') + '</span>'
      + '<span class="picker-body"><span class="picker-name-row">' + ic(n.up ? 'pulse' : 'stop', 11)
      + '<span class="picker-name">' + esc(n.name) + '</span></span>'
      + '<span class="picker-sub">' + esc(sub) + '</span></span>'
      + tag + '</button>';
  }).join('');
  return '<aside class="picker" aria-label="网卡列表">'
    + pickerHeader('网卡列表', NICS.length + ' 张')
    + '<div class="picker-hint">' + esc(hint) + '</div>'
    + '<div class="picker-list" data-scroll="picker">' + (rows || '<div class="picker-empty">未发现可抓包接口（需要 Npcap + 管理员权限）</div>') + '</div>'
    + '</aside>';
}
function renderAppPicker(){
  const running = APPS.filter(a => a.group === 'running');
  const q = state.pickerQuery.trim().toLowerCase();
  const matched = running.filter(a => !q || a.name.toLowerCase().includes(q) || a.id.includes(q)
    || (a.detail || '').toLowerCase().includes(q) || (a.instances || '').toLowerCase().includes(q));
  /* 已选目标置顶，避免被长列表埋没（与实现 RefreshAppPickerList 一致） */
  const ordered = matched.slice().sort((a, b) => (state.selectedApps.includes(b.id) ? 1 : 0) - (state.selectedApps.includes(a.id) ? 1 : 0));
  const hint = state.capturing && state.captureMode === 'app'
    ? '抓包中：点击勾选 / 取消目标（热更新，不中断抓包）'
    : '点击勾选目标应用；多目标 / 排除项 / 含子进程请点「选择应用…」';
  const rows = ordered.map(a => {
    const on = state.selectedApps.includes(a.id);
    return '<button class="picker-row ' + (on ? 'on' : '') + '" data-act="toggle-app" data-app="' + esc(a.id) + '" aria-pressed="' + on + '" title="' + esc(a.name + ' · ' + a.detail) + '">'
      + '<span class="picker-mark">' + (on ? '☑' : '☐') + '</span>'
      + '<span class="picker-body"><span class="picker-name-row">'
      + '<span class="picker-name">' + esc(a.name) + '</span>'
      + '<span class="picker-pid">PID ' + a.pid + '</span></span>'
      + '<span class="picker-sub">' + esc(a.instances + ' · ' + a.detail) + '</span></span>'
      + '</button>';
  }).join('');
  const empty = running.length === 0 ? '未发现运行中应用（可点「刷新」）' : '没有匹配「' + esc(state.pickerQuery.trim()) + '」的应用';
  return '<aside class="picker" aria-label="应用列表">'
    + pickerHeader('应用列表', '运行中 ' + running.length + ' 个')
    + '<div class="picker-search"><label class="search-field">' + ic('search', 13)
    + '<input data-role="picker-search" data-focus="picker-search" type="text" placeholder="搜索应用名 / PID / 路径" value="' + esc(state.pickerQuery) + '" autocomplete="off" aria-label="搜索应用"></label></div>'
    + '<div class="picker-hint">' + esc(hint) + '</div>'
    + '<div class="picker-list" data-scroll="picker">' + (rows || '<div class="picker-empty">' + empty + '</div>') + '</div>'
    + '</aside>';
}

/* v3.5：并排三窗口已取消——一页一条通道，工具经工具栏二级菜单进右侧功能坞（§29.10） */

/* v3.7：网卡工作台按 easytshark 重组——四视图（数据包 / 通信会话 / 统计分析 / 进程分析）；
 * v3.12：分类逻辑改为左侧分组导航（NIC_NAV：数据包 / 通信会话 / 进程分析 / 统计分析）+ 过滤表达式 + 分页 + 底部协议解析与字节面板。 */
/* 国家/归属地徽标：用色块 + 文字码，不引外链旗标图片（离线可用） */
function ccTag(cc){
  const cls = cc === 'LAN' ? 'cc-lan' : cc === 'MC' ? 'cc-mc' : 'cc-geo';
  return '<span class="cc ' + cls + '">' + esc(cc) + '</span>';
}
function ntag(name){
  const c = String(name || '').toLowerCase().replace(/[^a-z0-9]/g, '');
  return '<span class="ntag nt-' + c + '">' + esc(name) + '</span>';
}
/* 信息列：协议摘要 + 能拿到的域名（网卡看不到 URL 路径时只给协议语义） */
const NIC_INFO = {
  SSH:'SSH 加密通道数据',
  'TLS 1.3':'Client Hello / Application Data',
  'TLS 1.2':'Application Data',
  QUIC:'QUIC 短包头 · 1-RTT',
  mDNS:'Standard query 0x0000 A'
};
function nicInfo(p){
  const host = urlHost(p.url);
  return (host ? host + ' · ' : '') + (NIC_INFO[p.proto] || (p.proto + ' 数据'));
}
/* ============ v3.10：抓包列表表头可拖拽调列宽 + 超宽横向滚动 ============
 * 每张表在 TABLE_COLS 里声明默认列宽（px）；拖拽 / 双击重置写回 state.colWidths[表键]，
 * 重渲染保持；表格宽度 = 各列宽之和，超过容器时 .pkt-list 横向滚动（不再压缩列宽）。 */
const TABLE_COLS = {
  'nic-packet': [50, 92, 132, 124, 56, 132, 124, 56, 58, 52, 220, 52],
  'nic-flow': [168, 168, 96, 96, 64, 56, 88, 220],
  'nic-stats': [44, 240, 70, 84, 220],
  'nic-process': [120, 260, 64, 84, 56, 180],
  'txn-req-app': [50, 54, 90, 110, 70, 56, 240, 72, 62, 64],
  'txn-req-web': [50, 54, 90, 104, 70, 56, 260, 72, 62, 64],
  'txn-group-app': [110, 66, 60, 60, 80, 150, 56, 150],
  'txn-group-web': [170, 60, 150, 80, 140, 86, 150],
  'txn-stats': [44, 240, 70, 84, 220],
  'txn-block': [64, 96, 44, 260, 64, 44],
  'batch': [52, 64, 220, 220, 52]
};
function tableColWidths(key){
  const defs = TABLE_COLS[key] || [];
  const saved = state.colWidths[key] || [];
  return defs.map((d, i) => (saved[i] > 0 ? saved[i] : d));
}
function tableColgroup(key){
  return '<colgroup>' + tableColWidths(key).map((w, i) => '<col data-col="' + key + ':' + i + '" style="width:' + w + 'px">').join('') + '</colgroup>';
}
function tableThead(key, labels){
  return '<thead><tr>' + labels.map((l, i) => {
    const text = Array.isArray(l) ? l[0] : l;
    const cls = Array.isArray(l) && l[1] ? ' class="' + l[1] + '"' : '';
    return '<th' + cls + ' data-col="' + key + ':' + i + '">' + text
      + '<span class="col-resize" data-resize="' + key + ':' + i + '" title="拖动调整列宽 · 双击恢复默认" aria-hidden="true"></span></th>';
  }).join('') + '</tr></thead>';
}
function tableOpen(key, cls){
  const total = tableColWidths(key).reduce((a, b) => a + b, 0);
  return '<table class="pkt-table' + (cls ? ' ' + cls : '') + '" data-table="' + key + '" style="width:' + total + 'px">';
}
function nicPacketTable(list){
  const rows = list.map(p => {
    const a = parseEndpoint(p.src), b = parseEndpoint(p.dst);
    const ga = ipMeta(a.ip), gb = ipMeta(b.ip);
    const on = state.detailOpen && state.detailId === p.seq;
    const info = nicInfo(p);
    return '<tr class="pkt-row ' + (on ? 'on ' : '') + (p.late ? 'late ' : '') + (p.status === 'blocked' ? 'bad' : '') + '" data-act="select-packet" data-id="' + p.seq + '" tabindex="0">'
      + '<td class="c-seq">' + p.seq + '</td>'
      + '<td class="c-time">' + esc(p.time) + '</td>'
      + '<td class="c-ip">' + ccTag(ga.cc) + esc(a.ip) + '</td>'
      + '<td class="c-geo" title="' + esc(ga.region) + '">' + esc(ga.region) + '</td>'
      + '<td class="c-port">' + esc(a.port) + '</td>'
      + '<td class="c-ip">' + ccTag(gb.cc) + esc(b.ip) + '</td>'
      + '<td class="c-geo" title="' + esc(gb.region) + '">' + esc(gb.region) + '</td>'
      + '<td class="c-port">' + esc(b.port) + '</td>'
      + '<td>' + ntag(nicMainProto(p)) + '</td>'
      + '<td class="c-len">' + p.len + '</td>'
      + '<td class="c-info" title="' + esc(info) + '">' + (p.late ? '<span class="late-tag">迟到 +' + p.lateMs + 'ms</span>' : '') + esc(info) + '</td>'
      + '<td><button class="row-act" data-act="nic-flow-open" data-key="' + esc(flowKey(p)) + '" title="查看相关会话">会话</button></td>'
      + '</tr>';
  }).join('');
  return '<div class="pkt-list" data-scroll="pk">' + tableOpen('nic-packet')
    + tableColgroup('nic-packet')
    + tableThead('nic-packet', ['序号', '时间', '源 IP', '源归属地', '源端口', '目的 IP', '目的归属地', '目的端口', '协议', ['长度', 'c-len'], '信息', '操作'])
    + '<tbody>' + (rows || '<tr><td colspan="12" class="empty-row">当前分类无匹配包（分类只影响显示，不丢包）</td></tr>') + '</tbody></table></div>';
}
function nicFlowTable(flows){
  const rows = flows.map(f => {
    const ga = ipMeta(f.ip1), gb = ipMeta(f.ip2);
    const app = f.app ? (APP_BY_ID[f.app] || UNKNOWN_APP) : UNKNOWN_APP;
    const on = state.nicFlowFocus === f.key;
    return '<tr class="pkt-row ' + (on ? 'on' : '') + '" data-act="nic-flow-pick" data-key="' + esc(f.key) + '" tabindex="0">'
      + '<td class="c-flow">' + ccTag(ga.cc) + esc(f.ip1) + '<span class="muted">:' + esc(f.port1) + '</span></td>'
      + '<td class="c-flow">' + ccTag(gb.cc) + esc(f.ip2) + '<span class="muted">:' + esc(f.port2) + '</span></td>'
      + '<td class="c-app">' + appIco(app, 'sm') + '<span class="c-app-name">' + esc(app.name) + '</span></td>'
      + '<td>' + ntag(f.proto) + '<span class="muted">' + esc(f.transport) + '</span></td>'
      + '<td class="c-time">' + esc(f.start) + '</td>'
      + '<td class="c-len">' + esc(f.duration) + '</td>'
      + '<td class="c-len">' + f.packets + ' / ' + f.bytes + ' B</td>'
      + '<td class="c-info" title="' + esc(f.domains.join(', ')) + '">' + (f.domains.length ? esc(f.domains.join('、')) : '<span class="dash">—</span>') + '</td>'
      + '</tr>';
  }).join('');
  return '<div class="pkt-list" data-scroll="flow">' + tableOpen('nic-flow')
    + tableColgroup('nic-flow')
    + tableThead('nic-flow', ['端点 1', '端点 2', '进程', '应用协议', '开始', '持续', ['包 / 字节', 'c-len'], '域名信息'])
    + '<tbody>' + (rows || '<tr><td colspan="8" class="empty-row">当前分类无会话</td></tr>') + '</tbody></table></div>';
}
function nicStatsTable(dim, list){
  const rows = nicStats(dim, list).map((r, i) => '<tr>'
    + '<td class="c-port">' + (i + 1) + '</td>'
    + '<td>' + esc(r.label) + '</td>'
    + '<td class="c-len">' + r.packets + '</td>'
    + '<td class="c-len">' + r.bytes + ' B</td>'
    + '<td><div class="stat-cell"><div class="bar"><i style="width:' + Math.max(2, r.pct) + '%"></i></div><span>' + r.pct + '%</span></div></td>'
    + '</tr>').join('');
  return '<div class="pkt-list" data-scroll="stats">' + tableOpen('nic-stats', 'nic-stat-table')
    + tableColgroup('nic-stats')
    + tableThead('nic-stats', ['#', dim === 'ip' ? '源 IP' : dim === 'protocol' ? '应用协议' : '对端国家', ['包数', 'c-len'], ['字节', 'c-len'], '占比（按字节）'])
    + '<tbody>' + (rows || '<tr><td colspan="5" class="empty-row">当前筛选无数据</td></tr>') + '</tbody></table></div>';
}
function nicProcessTable(list){
  const rows = nicProcesses(list).map(r => {
    const app = r.id === 'unknown' ? UNKNOWN_APP : (APP_BY_ID[r.id] || UNKNOWN_APP);
    const path = procPath(r.id);
    return '<tr>'
      + '<td class="c-app">' + appIco(app, 'sm') + '<span class="c-app-name">' + esc(app.name) + '</span></td>'
      + '<td class="nic-proc-path" title="' + esc(path) + '">' + esc(path) + '</td>'
      + '<td class="c-len">' + r.packets + '</td>'
      + '<td class="c-len">' + r.bytes + ' B</td>'
      + '<td class="c-len">' + r.flows + '</td>'
      + '<td>' + r.protos.map(ntag).join('') + '</td>'
      + '</tr>';
  }).join('');
  return '<div class="pkt-list" data-scroll="proc">' + tableOpen('nic-process')
    + tableColgroup('nic-process')
    + tableThead('nic-process', ['进程', '可执行文件', ['包数', 'c-len'], ['字节', 'c-len'], ['会话', 'c-len'], '应用协议'])
    + '<tbody>' + (rows || '<tr><td colspan="6" class="empty-row">当前筛选无进程流量</td></tr>') + '</tbody></table>'
    + '<div class="nic-hint">进程归属来自 §21 的 PID / 套接字证据：路径用于核对是否为目标进程，无归属证据的流量归入「未知」。</div></div>';
}
/* ============ v3.12：网卡工作台 easytshark 布局 ============
 * 左侧分组导航（数据包 / 通信会话 / 进程分析 / 统计分析）+ 过滤表达式与「查找」+
 * 数据包表（序号 / 时间 / 源 IP + 归属地 / 源端口 / 目的 IP + 归属地 / 目的端口 / 协议 / 长度 / 信息）+
 * 分页条 + 底部协议解析树与 Hex/ASCII 字节面板；右侧功能坞改为可收起抽屉（菜单选面板时展开）。 */
function nicPager(slice){
  const page = slice.page, pages = slice.pages, total = slice.total, per = slice.per;
  const nums = [];
  const push = n => { if (n >= 1 && n <= pages && nums.indexOf(n) < 0) nums.push(n); };
  push(1);
  for (let n = page - 1; n <= page + 1; n++) push(n);
  push(pages);
  nums.sort((x, y) => x - y);
  let pageBtns = '';
  nums.forEach((n, i) => {
    if (i && n - nums[i - 1] > 1) pageBtns += '<span class="pg-gap">…</span>';
    pageBtns += '<button class="pg' + (n === page ? ' on' : '') + '" data-act="nic-page" data-value="' + n + '">' + n + '</button>';
  });
  return '<div class="et-pager">'
    + '<span class="pg-total">共 <b>' + total + '</b> 条 · 第 ' + page + ' / ' + pages + ' 页</span>'
    + '<button class="pg" data-act="nic-page" data-value="' + Math.max(1, page - 1) + '" ' + (page <= 1 ? 'disabled' : '') + ' aria-label="上一页">‹</button>'
    + pageBtns
    + '<button class="pg" data-act="nic-page" data-value="' + Math.min(pages, page + 1) + '" ' + (page >= pages ? 'disabled' : '') + ' aria-label="下一页">›</button>'
    + '<span class="pg-size">每页 <select data-role="nic-pagesize" aria-label="每页条数">'
    + [50, 100, 200].map(n => '<option value="' + n + '"' + (per === n ? ' selected' : '') + '>' + n + ' 条</option>').join('')
    + '</select></span></div>';
}
/* 底部字节面板的视图：固定取原始帧（不受查看器里切换的来源影响） */
function nicInspectView(pkt){
  const sources = buildSources(pkt);
  const src = sources.find(s => s.key === 'raw') || sources[0];
  const data = src.bytes || new Uint8Array(0);
  const e = effectiveEncoding(data, 'auto');
  return { pkt:pkt, src:src, data:data, eff:e.effective, effKey:e.key, fallback:e.fallback };
}
function nicHexRows(view, maxBytes){
  const data = view.data, n = Math.min(data.length, maxBytes || 128), rows = [];
  for (let off = 0; off < n; off += 16){
    const end = Math.min(off + 16, n);
    let hex = '', txt = '';
    for (let i = off; i < end; i++){
      const b = data[i];
      hex += b.toString(16).toUpperCase().padStart(2, '0') + ' ';
      txt += (b >= 0x20 && b < 0x7F) ? String.fromCharCode(b) : '.';
    }
    rows.push('<div class="eth-row"><span class="eth-off">' + hexDigits(off, 4) + '</span><span class="eth-hex">' + hex + '</span><span class="eth-txt">' + esc(txt) + '</span></div>');
  }
  return rows.join('') || '<div class="eth-empty">暂无可显示字节</div>';
}
function nicProtoTree(pkt){
  const a = parseEndpoint(pkt.src), b = parseEndpoint(pkt.dst);
  const ga = ipMeta(a.ip), gb = ipMeta(b.ip);
  const layers = String(pkt.stack || pkt.proto).split('→').map(s => s.trim()).filter(Boolean);
  const node = (label, fields) => '<div class="pt-node"><div class="pt-head"><span class="pt-caret">▾</span><b>' + esc(label) + '</b></div><div class="pt-fields">'
    + fields.map(f => '<div class="pt-f"><span>' + esc(f[0]) + '</span><em title="' + esc(f[1]) + '">' + esc(f[1]) + '</em></div>').join('')
    + '</div></div>';
  const app = pkt.app ? (APP_BY_ID[pkt.app] || UNKNOWN_APP) : UNKNOWN_APP;
  let html = node('帧信息', [['接口', curNic().name], ['帧长度', pkt.len + ' B'], ['到达时间', pkt.time + (pkt.late ? '（迟到 +' + pkt.lateMs + 'ms）' : '')]]);
  html += node('互联网协议版本 4（IPv4）', [['源地址', a.ip + ' · ' + ga.region], ['目的地址', b.ip + ' · ' + gb.region], ['承载协议', nicTransport(pkt) === 'OTHER' ? pkt.proto : nicTransport(pkt)]]);
  if (layers.indexOf('TCP') >= 0) html += node('TCP 传输控制协议', [['源端口', a.port], ['目的端口', b.port], ['标志', 'PSH, ACK'], ['载荷长度', Math.max(0, pkt.len - 40) + ' B']]);
  else if (layers.indexOf('UDP') >= 0) html += node('UDP 用户数据报协议', [['源端口', a.port], ['目的端口', b.port], ['长度', Math.max(0, pkt.len - 28) + ' B']]);
  else html += node(pkt.proto + ' 协议', [['摘要', nicInfo(pkt)]]);
  const appLabel = pkt.proto === 'TLS 1.3' ? '传输层安全（TLS 1.3）' : pkt.proto === 'TLS 1.2' ? '传输层安全（TLS 1.2）' : pkt.proto + ' 应用层';
  html += node(appLabel, [['协议', pkt.proto], ['摘要', nicInfo(pkt)], ['归属', app.name + ' · ' + (OWNER_LABEL[pkt.owner] || pkt.owner)]]);
  return html;
}
function renderNicInspect(){
  if (!state.nicInspect) return '';
  const pkt = PACKETS.find(p => p.seq === state.detailId);
  if (!pkt){
    return '<div class="et-inspect"><div class="et-inspect-head"><b>协议解析与字节</b><span class="ei-hint">选择一条数据包查看协议树与十六进制字节</span>'
      + '<button class="ei-toggle" data-act="nic-inspect-toggle" title="收起协议解析面板">▾ 收起</button></div>'
      + '<div class="eth-empty">未选择数据包</div></div>';
  }
  const view = nicInspectView(pkt);
  return '<div class="et-inspect">'
    + '<div class="et-inspect-head"><b>协议解析 · 包 #' + pkt.seq + '</b>' + ntag(nicMainProto(pkt))
    + '<span class="ei-hint">' + esc(pkt.src) + ' → ' + esc(pkt.dst) + ' · ' + pkt.len + ' B · 原始帧前 ' + Math.min(view.data.length, 128) + ' 字节</span>'
    + '<button class="ei-toggle" data-act="nic-inspect-toggle" title="收起协议解析面板">▾ 收起</button></div>'
    + '<div class="et-inspect-body">'
    + '<div class="pt-tree" data-scroll="ptree">' + nicProtoTree(pkt) + '</div>'
    + '<div class="eth-pane" data-scroll="hexmini">' + nicHexRows(view, 128) + '</div>'
    + '</div></div>';
}
function renderNicWs(){
  /* v3.12：过滤表达式作用于 workPkts() 之上（表达式只影响显示，不改序号、不丢包） */
  const base = nicQueryFilter(workPkts(), state.nicQuery);
  const view = state.nicView || 'packet';
  const flows = nicFlows(base);
  const curTab = state.nicTab || 'all';
  const nav = '<aside class="et-nav" aria-label="网卡分类导航">' + NIC_NAV.map(g =>
    '<div class="et-group"><div class="et-cap">' + esc(g.title) + '</div>'
    + g.items.map(it => {
      const n = it.view === 'packet' ? nicFilterCats(base, it.tab).length
        : it.view === 'flow' ? nicFlowFilter(flows, it.tab).length
        : it.view === 'process' ? nicProcesses(base).length
        : null;
      const on = view === it.view && (it.view === 'process' || curTab === it.tab);
      return '<button class="et-item ' + (on ? 'on ' : '') + (n === 0 ? 'zero' : '') + '" data-act="nic-nav" data-view="' + it.view + '" data-tab="' + it.tab + '" title="' + esc(it.label) + '">'
        + '<span>' + esc(it.label) + '</span>' + (n == null ? '' : '<span class="n">' + n + '</span>') + '</button>';
    }).join('') + '</div>').join('') + '</aside>';
  const query = '<div class="et-query">'
    + '<span class="eq-ico">' + ic('search', 13) + '</span>'
    + '<input class="eq-input" data-role="nic-query" data-focus="nic-query" type="text" spellcheck="false" autocomplete="off" placeholder="过滤表达式：tcp.port == 443 · ip.addr == 10.0.2.15 · dns · arp …" value="' + esc(state.nicQuery) + '" aria-label="过滤表达式">'
    + '<button class="eq-find" data-act="nic-find">查找</button>'
    + (state.nicQuery ? '<button class="eq-clear" data-act="nic-query-clear" title="清空过滤表达式" aria-label="清空过滤表达式">' + ic('x', 11) + '</button>' : '')
    + '<span class="eq-quick">' + [['tcp','TCP'],['udp','UDP'],['dns','DNS'],['tls','TLS'],['http','HTTP'],['arp','ARP']].map(([q, l]) =>
        '<button class="eq-chip ' + (state.nicQuery.trim().toLowerCase() === q ? 'on' : '') + '" data-act="nic-query-chip" data-value="' + q + '">' + l + '</button>').join('') + '</span>'
    + '<span class="eq-count">共 <b>' + base.length + '</b> 条</span>'
    + '<button class="eq-toolbtn" data-act="dock-open" title="打开工具面板（功能坞）">' + ic('sliders', 11) + '<span>工具</span></button>'
    + '</div>';
  let body = '', foot = '';
  if (view === 'packet'){
    const rows = nicFilterCats(base, curTab);
    const slice = nicPageSlice(rows, state.nicPage, state.nicPageSize);
    body = nicPacketTable(slice.rows);
    foot = '<div class="et-foot">' + nicPager(slice)
      + '<button class="ei-mini ' + (state.nicInspect ? 'on' : '') + '" data-act="nic-inspect-toggle" title="显示 / 收起底部协议解析与字节面板">' + ic('cube', 11) + '<span>字节面板</span></button></div>';
  } else if (view === 'flow'){
    const rows = nicFlowFilter(flows, curTab);
    body = nicFlowTable(rows);
    foot = '<div class="et-foot"><span class="pg-total">共 <b>' + rows.length + '</b> 条会话</span><span class="pg-size">聚合键 = 传输层 + 端点对（不分方向）</span></div>';
  } else if (view === 'stats'){
    body = nicStatsTable(curTab, base);
    foot = '<div class="et-foot"><span class="pg-total">共 <b>' + nicStats(curTab, base).length + '</b> 项统计</span><span class="pg-size">占比按字节计算 · 合计恒等于全量</span></div>';
  } else {
    const procs = nicProcesses(base);
    body = nicProcessTable(base);
    foot = '<div class="et-foot"><span class="pg-total">共 <b>' + procs.length + '</b> 个进程</span><span class="pg-size">归属来自 PID / 套接字证据</span></div>';
  }
  return '<div class="ws ws-nic' + (state.dockOpen ? ' dock-open' : '') + '">'
    + nav
    + '<div class="et-main">' + query + '<div class="et-body">' + body + '</div>' + foot + (view === 'packet' ? renderNicInspect() : '') + '</div>'
    + (state.dockOpen ? renderDock(true) : '')
    + '</div>';
}
/* v3.8：应用 / Web 工作台按参考产品重排——
 *  应用（FatbeansCreater）：请求列表 / 应用会话 / 统计分析 / 拦截改写
 *  Web（Reqable）：请求列表 / 域名会话 / 统计分析 / 断点改写
 * 应用看进程归属，Web 看域名与解密状态；批量解码保留为视图条右侧的切换。 */
const TXN_COPY = {
  app:{ views:[['req','请求列表'],['group','应用会话'],['stats','统计分析'],['block','拦截改写']], group:'应用' },
  web:{ views:[['req','请求列表'],['group','域名会话'],['stats','统计分析'],['block','断点改写']], group:'域名' }
};
const TXN_SUBS = {
  app:{
    req:[['all','全部请求'],['http','HTTP'],['https','HTTPS'],['ws','WebSocket'],['blocked','已拦截'],['modified','已修改']],
    group:[['all','全部应用'],['running','运行中'],['other','其他应用']],
    stats:[['app','应用'],['host','域名'],['status','处理结果'],['proto','协议']],
    block:[]
  },
  web:{
    req:[['all','全部请求'],['http1','HTTP/1.1'],['http2','HTTP/2'],['ws','WebSocket'],['tunnel','隧道'],['blocked','已拦截']],
    group:[['all','全部域名'],['dec','已解密'],['tunnel','隧道']],
    stats:[['host','域名'],['status','处理结果'],['method','方法'],['proto','协议']],
    block:[]
  }
};
/* 归属质量标签（应用通道）：Exact / High / Inferred / Unknown，颜色区分可信度 */
function ownerTag(owner){
  return '<span class="otag ot-' + esc(owner) + '">' + esc(OWNER_LABEL[owner] || owner) + '</span>';
}
/* 加密状态标签（Web 通道）：已解密 / 明文 / 隧道（CONNECT 未解密） */
function cryptoTag(p){
  const c = txnCrypto(p);
  return '<span class="ntag nt-' + c.key + '">' + c.label + '</span>';
}
function cryptoOfKey(key){
  const label = key === 'tunnel' ? '隧道（未解密）' : key === 'dec' ? '已解密' : '明文';
  return '<span class="ntag nt-' + key + '">' + label + '</span>';
}
function txnStatusTags(st){
  const out = ['blocked', 'modified', 'sent'].filter(k => st[k])
    .map(k => '<span class="ntag nt-' + k + '">' + PKT_STATUS[k].label + ' ' + st[k] + '</span>');
  return out.length ? out.join('') : '<span class="muted">全部放行</span>';
}
/* v3.12：备注列取值（Fatbeans 封包列表的「备注」列）——按处理结果给出简短标注 */
function txnNote(p){
  return p.status === 'blocked' ? '拦截' : p.status === 'modified' ? '改写' : p.status === 'sent' ? '发送' : '';
}
/* v3.12：封包列表列对齐 FatbeansCreater —— 序号 / 备注 / 时间 / 进程 / 协议 / 方法 / 访问地址 / 状态 / 数据长度 / 归属或加密 */
function txnReqTable(mode, list){
  const appMode = mode === 'app';
  const rows = list.map(p => {
    const on = state.detailOpen && state.detailId === p.seq;
    const note = txnNote(p);
    return '<tr class="pkt-row ' + (on ? 'on ' : '') + (p.late ? 'late ' : '') + (p.status === 'blocked' ? 'bad' : '') + '" data-act="select-packet" data-id="' + p.seq + '" tabindex="0">'
      + '<td class="c-seq">' + p.seq + '</td>'
      + '<td>' + (note ? '<span class="note-tag">' + note + '</span>' : '<span class="dash">—</span>') + '</td>'
      + '<td class="c-time">' + esc(p.time) + '</td>'
      + (appMode
        ? '<td class="c-app">' + appIco(appOf(p), 'sm') + '<span class="c-app-name">' + esc(appOf(p).name) + '</span></td>'
        : '<td class="c-flow">' + esc(p.src) + '</td>')
      + '<td>' + ntag(p.proto) + '</td>'
      + '<td class="c-method">' + (p.method === '—' ? '<span class="dash">—</span>' : esc(p.method)) + '</td>'
      + '<td class="c-url" title="' + esc(p.url) + '"><b>' + esc(pktHost(p)) + '</b><span class="c-path">' + esc(pktPath(p)) + '</span></td>'
      + '<td>' + stTag(p.status) + '</td>'
      + '<td class="c-len">' + p.len + '</td>'
      + (appMode ? '<td>' + ownerTag(p.owner) + '</td>' : '<td>' + cryptoTag(p) + '</td>')
      + '</tr>';
  }).join('');
  const key = appMode ? 'txn-req-app' : 'txn-req-web';
  const head = ['序号', '备注', '时间', appMode ? '进程' : '来源', '协议', '方法', '访问地址', '状态', ['数据长度', 'c-len'], appMode ? '归属' : '加密'];
  return '<div class="pkt-list" data-scroll="txn">' + tableOpen(key) + tableColgroup(key) + tableThead(key, head) + '<tbody>'
    + (rows || '<tr><td colspan="10" class="empty-row">当前分类无匹配请求（分类只影响显示，不丢包）</td></tr>')
    + '</tbody></table></div>';
}
function txnGroupTable(mode, list){
  const rows = txnGroups(mode, list).map(g => {
    const on = state.wsFocus === g.key;
    if (mode === 'app'){
      const app = g.key === 'unknown' ? UNKNOWN_APP : (APP_BY_ID[g.key] || UNKNOWN_APP);
      return '<tr class="pkt-row ' + (on ? 'on' : '') + '" data-act="txn-group-pick" data-key="' + esc(g.key) + '" tabindex="0">'
        + '<td class="c-app">' + appIco(app, 'sm') + '<span class="c-app-name">' + esc(app.name) + '</span></td>'
        + '<td>' + (app.running ? '<span class="ntag nt-dec">运行中</span>' : '<span class="ntag">未运行</span>') + '</td>'
        + '<td class="c-len">' + g.reqs + '</td>'
        + '<td class="c-len">' + g.hosts.length + '</td>'
        + '<td class="c-len">' + g.bytes + ' B</td>'
        + '<td>' + g.protos.map(ntag).join('') + '</td>'
        + '<td>' + ownerTag(bestOwner(g.owners)) + '</td>'
        + '<td class="c-time">' + esc(g.first) + ' ~ ' + esc(g.last) + '</td>'
        + '</tr>';
    }
    return '<tr class="pkt-row ' + (on ? 'on' : '') + '" data-act="txn-group-pick" data-key="' + esc(g.key) + '" tabindex="0">'
      + '<td class="c-host">' + esc(g.key) + '</td>'
      + '<td class="c-len">' + g.reqs + '</td>'
      + '<td>' + g.protos.map(ntag).join('') + '</td>'
      + '<td class="c-len">' + g.bytes + ' B</td>'
      + '<td>' + txnStatusTags(g.statuses) + '</td>'
      + '<td>' + cryptoOfKey(g.crypto) + '</td>'
      + '<td class="c-time">' + esc(g.first) + ' ~ ' + esc(g.last) + '</td>'
      + '</tr>';
  }).join('');
  const appMode = mode === 'app';
  const key = appMode ? 'txn-group-app' : 'txn-group-web';
  const head = appMode
    ? ['应用', '状态', ['请求数', 'c-len'], ['主机数', 'c-len'], ['流量', 'c-len'], '协议', '归属', '首末时间']
    : ['域名', ['请求数', 'c-len'], '协议', ['流量', 'c-len'], '处理结果', '加密', '首末时间'];
  return '<div class="pkt-list" data-scroll="group">' + tableOpen(key) + tableColgroup(key) + tableThead(key, head)
    + '<tbody>' + (rows || '<tr><td colspan="' + (appMode ? 8 : 7) + '" class="empty-row">当前筛选无会话</td></tr>') + '</tbody></table></div>';
}
function txnStatsTable(dim, list){
  const rows = txnStats(dim, list).map((r, i) => '<tr>'
    + '<td class="c-port">' + (i + 1) + '</td>'
    + '<td>' + esc(r.label) + '</td>'
    + '<td class="c-len">' + r.reqs + '</td>'
    + '<td class="c-len">' + r.bytes + ' B</td>'
    + '<td><div class="stat-cell"><div class="bar"><i style="width:' + Math.max(2, r.pct) + '%"></i></div><span>' + r.pct + '%</span></div></td>'
    + '</tr>').join('');
  return '<div class="pkt-list" data-scroll="stats">' + tableOpen('txn-stats', 'nic-stat-table')
    + tableColgroup('txn-stats')
    + tableThead('txn-stats', ['#', esc(TXN_STAT_DIM[dim] || dim), ['请求数', 'c-len'], ['字节', 'c-len'], '占比（按请求数）'])
    + '<tbody>' + (rows || '<tr><td colspan="5" class="empty-row">当前筛选无数据</td></tr>') + '</tbody></table></div>';
}
function txnBlockTable(mode, list){
  const appMode = mode === 'app';
  const rows = txnBlock(list).map(p => {
    const on = state.detailOpen && state.detailId === p.seq;
    return '<tr class="pkt-row ' + (on ? 'on' : '') + '" data-act="select-packet" data-id="' + p.seq + '" tabindex="0">'
      + '<td class="c-time">' + esc(p.time) + '</td>'
      + '<td class="c-app">' + appIco(appOf(p), 'sm') + '<span class="c-app-name">' + esc(appOf(p).name) + '</span></td>'
      + '<td class="c-method">' + (p.method === '—' ? '<span class="dash">—</span>' : esc(p.method)) + '</td>'
      + '<td class="c-host" title="' + esc(p.url) + '">' + esc(pktHost(p)) + '<span class="muted">' + esc(pktPath(p)) + '</span></td>'
      + '<td>' + stTag(p.status) + '</td>'
      + '<td class="c-len">' + p.len + '</td>'
      + '</tr>';
  }).join('');
  return '<div class="pkt-list" data-scroll="block">' + tableOpen('txn-block')
    + tableColgroup('txn-block')
    + tableThead('txn-block', ['时间', '进程', '方法', '地址', '处理结果', ['大小', 'c-len']])
    + '<tbody>' + (rows || '<tr><td colspan="6" class="empty-row">没有拦截 / 修改的记录（规则开关见「' + (appMode ? '拦截器' : '断点') + '」面板）</td></tr>') + '</tbody></table>'
    + '<div class="nic-hint">' + (appMode
      ? '拦截与修改是 FatbeansCreater 的核心改写路径：命中拦截规则的事务停在这里等待放行，被修改的事务标注处理结果并可回放。'
      : '断点与改写是 Reqable 的核心调试路径：命中断点的事务在这里排队，修改后放行；未命中的请求不会进入本视图。')
    + '</div></div>';
}
function renderTxnWs(mode){
  /* v3.12：应用 / Web 工作台对齐 FatbeansCreater ——
   * 列表页签（封包列表 | 批量解码）+ 视图分类条（请求列表 / 会话 / 统计 / 拦截改写 + 子标签）+
   * 封包列表（序号 / 备注 / 时间 / 进程 / 协议 / 方法 / 访问地址 / 状态 / 数据长度 / 归属或加密）+
   * 底部列表筛选条（生效条件 chip + 清空 + 已选中字节）。 */
  const copy = TXN_COPY[mode];
  const list = workPkts();
  const view = state.wsView[mode] || 'req';
  const subs = (TXN_SUBS[mode] || {})[view] || [];
  /* 会话 / 统计视图没有「全部」语义，默认落到第一个子标签 */
  const tab = subs.some(s => s[0] === state.wsTab[mode]) ? state.wsTab[mode]
    : (view === 'req' || view === 'block' ? 'all' : (subs[0] || ['all'])[0]);
  const groups = txnGroups(mode, list);
  const num = id => view === 'req' ? txnFilter(mode, list, id).length
    : view === 'group' ? txnGroups(mode, txnFilter(mode, list, id)).length : 0;
  const batch = state.listTab === 'batch';
  const tabs = '<div class="fb-tabs">'
    + '<button class="fb-tab ' + (!batch ? 'on' : '') + '" data-act="list-tab" data-value="packets">封包列表</button>'
    + '<button class="fb-tab ' + (batch ? 'on' : '') + '" data-act="list-tab" data-value="batch">批量解码</button>'
    + '<span class="fb-tabs-r">已捕获 <b>' + PACKETS.length + '</b> · 已显示 <b>' + list.length + '</b> · ' + copy.group + ' <b>' + groups.length + '</b></span></div>';
  const viewbar = '<div class="fb-views">' + copy.views.map(([v, label]) =>
    '<button class="fv ' + (view === v && !batch ? 'on' : '') + '" data-act="txn-view" data-value="' + v + '">' + label + '</button>').join('')
    + (subs.length ? '<span class="fv-sep"></span>' + subs.map(([id, label]) => {
        const n = view === 'stats' ? null : num(id);
        return '<button class="fv fv-sub ' + (tab === id ? 'on' : '') + (n === 0 ? ' zero' : '') + '" data-act="txn-tab" data-value="' + id + '">'
          + esc(label) + (n == null ? '' : '<span class="n">' + n + '</span>') + '</button>';
      }).join('') : '')
    + '</div>';
  const body = batch ? renderBatchView(list)
    : view === 'group' ? txnGroupTable(mode, txnFilter(mode, list, tab))
    : view === 'stats' ? txnStatsTable(tab, list)
    : view === 'block' ? txnBlockTable(mode, list)
    : txnReqTable(mode, txnFilter(mode, list, tab));
  /* 底部列表筛选条：当前生效的快捷筛选条件（点击 chip 移除该条件）+ 清空 + 已选中字节 */
  const f = state.filter, active = [];
  const fl = { dir:{ out:'发送', in:'接收' }, proto:{ TCP:'TCP', UDP:'UDP', HTTP:'HTTP', HTTPS:'HTTPS', WS:'WS/WSS' }, method:{ GET:'GET', POST:'POST' }, status:{ pass:'正常放行', blocked:'已拦截', modified:'已修改', sent:'已发送' } };
  if (f.dir !== 'all') active.push(['dir', fl.dir[f.dir] || f.dir]);
  if (f.proto !== 'all') active.push(['proto', fl.proto[f.proto] || f.proto]);
  if (f.method !== 'all') active.push(['method', f.method]);
  if (f.status !== 'all') active.push(['status', fl.status[f.status] || f.status]);
  const selPkt = state.detailOpen && state.detailId != null ? PACKETS.find(p => p.seq === state.detailId) : null;
  const listFilter = '<div class="fb-listfilter">'
    + '<span class="lf-cap">列表筛选（左键修改，右键删除）</span>'
    + (active.length
      ? active.map(([k, label]) => '<button class="lf-chip" data-act="filter-clear-key" data-key="' + k + '" title="点击移除该筛选条件">' + esc(label) + ic('x', 9) + '</button>').join('')
      : '<span class="lf-none">无筛选条件 · 显示全部</span>')
    + '<button class="lf-clear" data-act="filter-clear">清空</button>'
    + '<span class="lf-right">已选中 <b>' + (selPkt ? selPkt.len : 0) + '</b> 字节</span>'
    + '</div>';
  return '<div class="ws ws-txn"><div class="ws-left">' + tabs + viewbar + body + listFilter + '</div>' + renderDock() + '</div>';
}
function renderWsDesktop(){
  if (state.captureMode === 'nic') return renderNicWs();   /* v3.7：网卡页走 easytshark 式四视图 */
  return renderTxnWs(state.captureMode);                  /* v3.8：应用 / Web 走 FatbeansCreater / Reqable 式四视图 */
}
/* 批量解码：只对勾选包执行；失败行内标注，不中断其他行 */
function renderBatchView(list){
  const ids = state.batchSel.length ? state.batchSel : list.slice(0, 2).map(p => p.seq);
  const rows = PACKETS.filter(p => ids.includes(p.seq)).map(p => {
    const view = resolveView(p);
    const hex = view.data.slice(0, 16).map(b => b.toString(16).toUpperCase().padStart(2, '0')).join(' ');
    const text = textOfSlice(view.data.slice(0, 16), view.effKey).replace(/\s+/g, ' ').slice(0, 24);
    return '<tr><td class="mono">#' + p.seq + '</td><td class="mono">' + esc(p.proto) + '</td><td class="mono" title="' + esc(hex) + '">' + esc(hex) + '…</td><td>' + esc(text) + '…</td><td><span class="tag">自动</span></td></tr>';
  }).join('');
  return '<div class="pkt-list" data-scroll="batch">' + tableOpen('batch', 'batch-table')
    + tableColgroup('batch')
    + tableThead('batch', ['包', '协议', 'Hex 预览', '文本预览', '解码'])
    + '<tbody>' + (rows || '<tr><td colspan="5" class="empty-row">勾选左侧包后这里显示解码结果</td></tr>') + '</tbody></table>'
    + '<div class="dp-hint" style="padding:8px 10px">批量解码仅处理勾选包；单行失败只在该行标注（F249）。选中行仍可打开字节查看器做逐字节核对。</div></div>';
}

function renderDetailPanel(){
  if (!state.detailOpen || state.detailId == null){
    return '<aside class="detail detail-empty"><div class="de-ico">' + ic('pulse', 22) + '</div>'
      + '<p>选择一条包查看详情</p><span>归属依据、五元组与后续操作（备注 / AI 分析 / 改包草案）</span></aside>';
  }
  const pkt = PACKETS.find(x => x.seq === state.detailId);
  if (!pkt) return renderDetailPanelEmpty();
  return '<aside class="detail">'
    + '<div class="detail-head"><h3>包 #' + pkt.seq + '</h3>'
      + '<button class="icon-btn" data-act="open-menu" data-id="' + pkt.seq + '" data-trigger="OverflowButton" aria-label="更多操作" title="更多操作（⋯ 溢出按钮）">' + ic('more', 14) + '</button>'
      + '<button class="icon-btn" data-act="close-detail" aria-label="关闭详情">' + ic('x', 13) + '</button></div>'
    + detailTags(pkt)
    + detailKv(pkt)
    + detailNote(pkt)
    + detailActions(pkt)
    + '</aside>';
}
function renderDetailPanelEmpty(){
  return '<aside class="detail detail-empty"><p>包不存在</p></aside>';
}

/* 归属诊断（桌面） */
function metricCards(n, mobile){
  const cls = mobile ? 'm-metric' : 'metric';
  return METRICS.slice(0, n).map(m => '<div class="' + cls + '">'
    + '<div class="m-k">' + esc(m.k) + '</div>'
    + '<div class="m-v ' + (m.good ? 'good' : '') + '">' + esc(m.v) + '</div>'
    + '<div class="m-s">' + esc(m.s) + '</div></div>').join('');
}
function distBar(){
  return '<div class="dist-bar"><span class="seg-exact" style="width:86%"></span><span class="seg-high" style="width:11%"></span><span class="seg-inf" style="width:2.1%"></span><span class="seg-unk" style="width:0.9%"></span></div>'
    + '<div class="dist-legend">'
    + '<span><i class="seg-exact"></i>Exact<b>86%</b></span>'
    + '<span><i class="seg-high"></i>High<b>11%</b></span>'
    + '<span><i class="seg-inf"></i>Inferred<b>2.1%</b></span>'
    + '<span><i class="seg-unk"></i>Unknown<b>0.9%</b></span></div>';
}
function compRow(c){
  return '<div class="comp-row"><span class="st-dot st-' + c[2] + '"></span><span class="comp-name">' + esc(c[0]) + '</span><span class="comp-v">' + esc(c[1]) + '</span></div>';
}
function diagDetailTable(){
  return '<table class="mini-table">'
    + '<colgroup><col style="width:64px"><col style="width:46px"><col style="width:64px"><col style="width:220px"><col></colgroup>'
    + '<thead><tr><th>类型</th><th>序号</th><th>应用</th><th>流</th><th>说明</th></tr></thead><tbody>'
    + '<tr><td><span class="late-tag">迟到</span></td><td>1038</td><td>Chrome</td><td class="mono">10.0.2.15:52341 → 142.250.72.14:443</td><td>水位 20ms 后到达（+18ms），追加尾部不重排；序号保持 1038</td></tr>'
    + '<tr><td>' + ownerBadge('unknown') + '</td><td>1044</td><td>未知</td><td class="mono">192.168.1.20:5353 → 224.0.0.251:5353</td><td>mDNS 组播无进程证据，AttributionGate 150ms 后按序释放</td></tr>'
    + '<tr><td><span class="tag">缺口</span></td><td>—</td><td>—</td><td class="mono">—</td><td>无缺口（捕获窗口 #1036–#1047 连续）</td></tr>'
    + '</tbody></table>';
}
function diagDetailList(){
  return '<div class="d-row"><div class="d-top"><span class="late-tag">迟到</span><b>#1038</b><span>Chrome</span></div>'
    + '<div class="d-flow">10.0.2.15:52341 → 142.250.72.14:443</div>'
    + '<div class="d-note">水位 20ms 后到达（+18ms），追加尾部不重排；序号保持 1038。</div></div>'
    + '<div class="d-row"><div class="d-top">' + ownerBadge('unknown') + '<b>#1044</b><span>未知</span></div>'
    + '<div class="d-flow">192.168.1.20:5353 → 224.0.0.251:5353</div>'
    + '<div class="d-note">mDNS 组播无进程证据，AttributionGate 150ms 后按序释放。</div></div>'
    + '<div class="d-row"><div class="d-top"><span class="tag">缺口</span><span>无缺口</span></div>'
    + '<div class="d-note">捕获窗口 #1036–#1047 连续，capture_gaps 为空。</div></div>';
}
function renderDiagDesktop(){
  const comps = META[state.platform].diag;
  return '<div class="diag" data-scroll="diag">'
    + '<div class="diag-grid">' + metricCards(6, false) + '</div>'
    + '<div class="diag-two">'
    + '<section class="panel-card"><h4>归属分布（最近 10,000 包）</h4>' + distBar() + '</section>'
    + '<section class="panel-card"><h4>归属组件 · ' + esc(META[state.platform].name) + '</h4><div class="comp-list">' + comps.map(compRow).join('') + '</div></section>'
    + '</div>'
    + '<section class="panel-card"><h4>异常明细：迟到包与未归属</h4>' + diagDetailTable() + '</section>'
    + '</div>';
}

/* 应用选择器（桌面：模态对话框；移动：全屏/底部 Sheet 共用列表片段） */
function renderPickerGroups(){
  const q = state.appQuery.trim().toLowerCase();
  const groups = [['running','运行中'],['other','其他应用']];
  let html = '';
  groups.forEach(([g, label]) => {
    const arr = APPS.filter(a => a.group === g && (!q || a.name.toLowerCase().includes(q) || a.detail.toLowerCase().includes(q) || a.id.includes(q)));
    if (!arr.length) return;
    html += '<div class="pk-group">' + label + ' · ' + arr.length + '</div><div class="pk-group-body">' + arr.map(appRow).join('') + '</div>';
  });
  if (!html) html = '<div class="pk-empty">没有匹配“' + esc(state.appQuery.trim()) + '”的应用</div>';
  return html;
}
function appRow(a){
  const sel = state.selectedApps.includes(a.id);
  return '<button class="app-row ' + (sel ? 'sel' : '') + '" data-act="toggle-app" data-app="' + a.id + '" role="checkbox" aria-checked="' + sel + '">'
    + appIco(a)
    + '<span class="app-meta"><span class="app-name">' + esc(a.name) + (a.running ? '<span class="app-tag">运行中</span>' : '') + '</span>'
    + '<span class="app-sub">' + esc(a.instances) + ' · ' + esc(a.detail) + '</span></span>'
    + '<span class="app-check ' + (sel ? 'on' : '') + '">' + ic('check', 12) + '</span>'
    + '</button>';
}
function pickerSearchField(placeholder){
  return '<label class="search-field">' + ic('search', 15)
    + '<input data-focus="app-search" data-role="app-search" type="text" placeholder="' + esc(placeholder) + '" value="' + esc(state.appQuery) + '" autocomplete="off" aria-label="搜索应用"></label>';
}
function renderPickerDialog(){
  const n = state.selectedApps.length;
  return '<div class="modal-mask" data-act="close-apps"></div>'
    + '<div class="picker-dialog" role="dialog" aria-modal="true" aria-label="选择目标应用">'
    + '<div class="pk-head"><h3>选择目标应用</h3><span class="pk-hint">按应用定向抓包 · §21</span>'
    + '<button class="icon-btn" data-act="close-apps" aria-label="关闭">' + ic('x', 15) + '</button></div>'
    + '<div class="pk-search">' + pickerSearchField('搜索应用名称、PID 或路径') + '</div>'
    + '<div class="pk-list" data-scroll="pk">' + renderPickerGroups() + '</div>'
    + '<div class="pk-foot"><span class="pk-count">已选 <b>' + n + '</b> 个应用 · 仅捕获所选应用流量</span>'
    + '<button class="btn" data-act="clear-apps" ' + (n ? '' : 'disabled') + '>清空</button>'
    + '<button class="btn primary" data-act="apply-apps" ' + (n ? '' : 'disabled') + '>开始定向抓包（' + n + '）</button></div>'
    + '</div>';
}

function renderDesktop(){
  const m = META[state.platform];
  /* v3.5：一页一条通道——诊断页无抓包骨架，其余三页都是「单窗工作台 + 工具二级菜单」；v3.9 微信与小程序页为独立页面（自带环境条）
   * v3.12：网卡页用 easytshark 布局（过滤表达式在数据包面板内，不再叠一条筛选栏）；
   * 应用 / Web 页用 Fatbeans 布局（快捷筛选行在主工具栏下方）。 */
  const content = state.page === 'diag' ? renderDiagDesktop() : state.page === 'wechat' ? renderWechatDesktop() : renderWsDesktop();
  const overlay = state.appPicker ? renderPickerDialog() : '';
  const svc = (k, label) => '<button class="sb-svc ' + (state.services[k] ? 'on' : '') + '" data-act="svc-toggle" data-svc="' + k + '" title="' + esc(label) + '：点击启停（二次确认）"><i class="d"></i>' + esc(label) + '</button>';
  const isCapPage = state.page === 'workspace' || state.page === 'apps' || state.page === 'web';
  const chrome = isCapPage
    ? renderSessBar() + renderTargetBar() + renderToolbar() + renderMenuBar() + (state.captureMode === 'nic' ? '' : renderFilterbar())
    : '';
  /* v3.10：网卡 / 应用页在工作台左侧加选择列表（列表选择替代目标条横向 chips），可折叠 */
  const hasPicker = (state.page === 'workspace' || state.page === 'apps') && !state.pickerCollapsed;
  const pageContent = hasPicker
    ? '<div class="page-area">' + renderPicker() + '<div class="page-body">' + content + '</div></div>'
    : content;
  /* v3.12：状态栏按参考软件重排——网卡页 = 数据包总数 / 总字节数 / 显示 / 网卡（easytshark）；
   * 应用 / Web 页 = 当前配置 + 已捕获 / 已显示 / 已拦截 / 已修改 / 已发送 / 已选中字节（Fatbeans）。 */
  const blocked = PACKETS.filter(p => p.status === 'blocked').length;
  const modified = PACKETS.filter(p => p.status === 'modified').length;
  const sent = PACKETS.filter(p => p.status === 'sent').length;
  const selPkt = state.detailOpen && state.detailId != null ? PACKETS.find(p => p.seq === state.detailId) : null;
  const totalBytes = PACKETS.reduce((n, p) => n + p.len, 0);
  const sb = state.page === 'workspace'
    ? '<div class="statusbar">'
      + '<span class="live ' + (state.capturing ? '' : 'off') + '"></span><span>' + (state.capturing ? '抓包中' : '已停止') + ' · ' + esc(m.capture) + '</span>'
      + '<span>数据包总数：<b>' + PACKETS.length.toLocaleString('en-US') + '</b> 个</span>'
      + '<span>总字节数：<b>' + totalBytes.toLocaleString('en-US') + '</b></span>'
      + '<span>显示 <b>' + workPkts().length + '</b></span>'
      + '<span>' + esc(selectedNics().map(n => n.name).join(' + ')) + '</span>'
      + '<span class="sb-r">' + svc('proxy','代理') + svc('api','API') + svc('webhook','WebHook') + svc('mcp','MCP') + '</span>'
      + '</div>'
    : '<div class="statusbar">'
      + '<span class="live ' + (state.capturing ? '' : 'off') + '"></span><span>当前配置：默认配置 · ' + (state.capturing ? '抓包中' : '已停止') + ' · ' + esc(MODE_LABEL[state.captureMode]) + '通道</span>'
      + '<span>已捕获 <b>' + PACKETS.length.toLocaleString('en-US') + '</b></span><span>已显示 <b>' + workPkts().length + '</b></span>'
      + '<span>已拦截 <b>' + blocked + '</b></span><span>已修改 <b>' + modified + '</b></span><span>已发送 <b>' + sent + '</b></span>'
      + '<span>已选中：<b>' + (selPkt ? selPkt.len : 0) + '</b> 字节</span>'
      + '<span class="sb-r">' + svc('proxy','代理') + svc('api','API') + svc('webhook','WebHook') + svc('mcp','MCP') + '</span>'
      + '</div>';
  return '<div class="deck deck-desktop">'
    + '<div class="win win-' + state.platform + '">'
    + renderTitlebar()
    + '<div class="win-body">' + renderSide()
    + '<section class="main">' + chrome
    + '<div class="main-content">' + pageContent + '</div></section></div>'
    + sb
    + overlay
    + renderDialogs()
    + renderBinaryViewerDesktop()
    + renderContextMenuDesktop()
    + '</div></div>';
}
/* v3.0 对话框：捕获配置 / 代理服务器 / 二级代理 / 关于 */
