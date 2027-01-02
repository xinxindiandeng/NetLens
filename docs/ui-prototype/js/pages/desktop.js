/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.22）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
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
      + '<button class="wc" data-act="win-min" aria-label="最小化">' + wcIcon('min') + '</button>'
      + '<button class="wc" data-act="win-max" aria-label="最大化" title="最大化 / 还原（原型内真实生效）">' + wcIcon('max') + '</button>'
      + '<button class="wc close" data-act="win-close" aria-label="关闭">' + wcIcon('x') + '</button>'
      + '</div></div>';
  }
  if (p === 'linux'){
    return '<div class="titlebar">'
      + '<div class="hb-left"><button class="icon-btn" data-act="cmdk-open" title="主菜单（等价于 Ctrl+K 命令面板）">' + ic('menu', 15) + '</button></div>'
      + '<div class="hb-title">' + esc(PAGE_NAME[state.page]) + ' — NetLens</div>'
      + '<div class="hb-right"><button class="hb-close" data-act="win-close" aria-label="关闭">' + ic('x', 11) + '</button></div>'
      + '</div>';
  }
  return '<div class="titlebar">'
    + '<div class="traffic"><span class="tl red"></span><span class="tl yellow"></span><span class="tl green"></span></div>'
    + '<div class="mac-title">NetLens — ' + esc(PAGE_NAME[state.page]) + '</div>'
    + '<div class="mac-right">'
    + '<button class="icon-btn" data-act="cmdk-open" aria-label="搜索">' + ic('search', 14) + '</button>'
    + '<button class="icon-btn" data-act="export-har" aria-label="导出" title="导出当前过滤为 HAR（仅元数据）">' + ic('share', 14) + '</button>'
    + '</div></div>';
}

function renderSide(){
  /* v3.13：左侧导航改为 64px 图标轨（现代设计：少占宽度、低干扰、悬停提示）；
   * 三个抓包页（一页 = 一条通道）+ 诊断 + 微信专项 + 会话 / 配置入口 */
  const items = [
    ['workspace', '抓包工作台', 'pulse', 'nic'],
    ['apps', '应用抓包', 'apps', 'app'],
    ['web', 'Web 抓包', 'share', 'web']
  ];
  const railItem = ([k, label, icon, mode]) => '<button class="rail-item ' + (state.page === k ? 'on' : '') + '" data-act="page" data-value="' + k + '"' + (state.page === k ? ' aria-current="page"' : '') + ' title="' + label + ' · ' + MODE_LABEL[mode] + '通道' + (CHANNELS[mode].capturing ? '采集中' : '已停止') + '">'
    + ic(icon, 18) + '<span>' + label + '</span>'
    + '<i class="live rail-live ' + (CHANNELS[mode].capturing ? '' : 'off') + '"></i></button>';
  return '<aside class="side rail" aria-label="主导航">'
    + '<div class="rail-brand" title="NetLens"><span class="app-mark">N</span></div>'
    + '<nav class="rail-nav">' + items.map(railItem).join('') + '</nav>'
    + '<div class="rail-sep"></div>'
    + '<button class="rail-item ' + (state.page === 'diag' ? 'on' : '') + '" data-act="page" data-value="diag"' + (state.page === 'diag' ? ' aria-current="page"' : '') + ' title="归属诊断">' + ic('diag', 18) + '<span>归属诊断</span></button>'
    + '<button class="rail-item ' + (state.page === 'wechat' ? 'on' : '') + '" data-act="page" data-value="wechat"' + (state.page === 'wechat' ? ' aria-current="page"' : '') + ' title="微信与小程序">' + ic('cube', 18) + '<span>微信小程序</span>'
    + (!state.wxModuleEnabled ? '<i class="rail-badge">关</i>' : (!state.wxConsent ? '<i class="rail-badge">!</i>' : '')) + '</button>'
    + '<div class="rail-spacer"></div>'
    + '<button class="rail-item" data-act="open-dialog" data-dialog="sessions" title="会话管理（' + SESSIONS.length + '）">' + ic('clock', 18) + '<span>会话</span><i class="rail-badge">' + SESSIONS.length + '</i></button>'
    + '<button class="rail-item" data-act="open-dialog" data-dialog="config" title="配置中心 F4">' + ic('gear', 18) + '<span>配置</span></button>'
    + '</aside>';
}

/* v3.13：顶栏合并（会话 + 目标摘要 + 图标入口）——去掉旧的「会话条 + 目标条」两行，
 * 左侧列表折叠改为图标按钮（顶栏 + 列表头各一个），隐藏后留下 34px 细轨可一键展开。 */
function renderTopBar(){
  const s = curSession();
  const ro = s.status !== 'active';
  const mode = state.captureMode;
  const live = state.capturing && typeof engineLiveText === 'function' ? engineLiveText().replace(/^ · /, '') : '';
  let target = '', sub = '', act = '';
  if (mode === 'nic'){
    const picked = selectedNics();
    target = picked.length === 0 ? '未选网卡：在左侧列表点击选择'
      : picked.length === 1 ? picked[0].name + ' · ' + (picked[0].ipv4 && picked[0].ipv4 !== '—' ? picked[0].ipv4 : picked[0].id)
      : '已选 ' + picked.length + ' 张：' + picked.map(x => x.name).join(' + ');
    sub = NICS.length + ' 张网卡 · 混杂 ' + (NIC_CFG.promisc ? '开' : '关') + ' · BPF ' + esc(NIC_CFG.bpf || '无') + (live ? ' · ' + esc(live) : '');
    act = '<button class="icon-btn" data-act="open-dialog" data-dialog="nic" title="网卡与捕获过滤器" aria-label="捕获过滤">' + ic('sliders', 15) + '</button>';
  } else if (mode === 'web'){
    target = 'Web 代理 · ' + WEB_CFG.listen;
    sub = 'HTTPS 解密 ' + (WEB_CFG.httpsDecrypt ? '开' : '关') + ' · CA ' + esc(WEB_CFG.ca) + ' · 上游 ' + esc(PROXY_CFG.upstream ? PROXY_CFG.upstreamAddr : '直连') + ' · ' + esc(WEB_CFG.scope) + (live ? ' · ' + esc(live) : '');
    act = '<button class="icon-btn" data-act="open-dialog" data-dialog="proxy" title="代理设置" aria-label="代理设置">' + ic('gear', 15) + '</button>';
  } else {
    const sel = state.selectedApps.map(id => APP_BY_ID[id]).filter(Boolean);
    const names = sel.map(a => a.name);
    const listText = names.slice(0, 4).join('、') + (names.length > 4 ? ' 等' : '');
    target = sel.length ? '已选 ' + sel.length + ' 个：' + listText : '未选择目标应用：点「获取进程」选择程序';
    sub = '系统进程 ' + APPS.length + ' 个 · 运行中 ' + APPS.filter(a => a.running).length + ' 个' + (live ? ' · ' + esc(live) : '');
  }
  return '<div class="topbar">'
    + '<button class="tb-sess" data-act="open-dialog" data-dialog="sessions" title="会话管理：切换 / 新建 / 保存 / 导出">'
    + '<span class="ss-dot ' + (state.capturing ? 'on' : '') + '"></span><b>' + esc(s.name) + '</b>'
    + '<span class="tb-tag">' + MODE_LABEL[s.mode] + '</span>' + (ro ? '<span class="tb-tag warn">只读</span>' : '')
    + '</button>'
    + '<span class="tb-sep"></span>'
    + '<div class="tb-target" title="' + esc(target + ' · ' + sub) + '"><span class="tb-main' + (target.indexOf('未选') === 0 ? ' muted' : '') + '">' + esc(target) + '</span><span class="tb-sub">' + sub + '</span></div>'
    + '<div class="tb-right">' + act
    + '<button class="icon-btn" data-act="cmdk-open" title="命令面板 Ctrl+K" aria-label="命令面板">' + ic('search', 15) + '</button>'
    + '<button class="icon-btn ' + (state.pickerCollapsed ? '' : 'on') + '" data-act="toggle-picker" title="' + (state.pickerCollapsed ? '显示左侧列表' : '隐藏左侧列表，让抓包区更宽') + '" aria-label="' + (state.pickerCollapsed ? '显示左侧列表' : '隐藏左侧列表') + '">' + ic('panel', 16) + '</button>'
    + '<button class="icon-btn" data-act="open-dialog" data-dialog="config" title="配置中心 F4" aria-label="配置中心">' + ic('gear', 15) + '</button>'
    + '</div></div>';
}
/* 左侧列表：可折叠（头部面板图标 / 顶栏图标），折叠后留 34px 细轨 + 数量徽标，点击即展开 */
function pickerHeader(title, countText, extra){
  return '<div class="picker-head"><span class="picker-title">' + esc(title) + '</span>'
    + '<span class="picker-count">' + esc(countText) + '</span>'
    + '<span class="picker-acts">' + (extra || '')
    + '<button class="picker-ico" data-act="picker-refresh" title="刷新列表" aria-label="刷新列表">' + ic('refresh', 13) + '</button>'
    + '<button class="picker-ico" data-act="toggle-picker" title="隐藏列表（收起左侧栏）" aria-label="隐藏列表">' + ic('panel', 13) + '</button>'
    + '</span></div>';
}
function renderPickerRail(label, count){
  return '<aside class="picker-rail" aria-label="' + esc(label) + '列表（已收起）">'
    + '<button class="rail-expand" data-act="toggle-picker" title="显示' + esc(label) + '列表" aria-label="显示' + esc(label) + '列表">' + ic('panel', 15) + '</button>'
    + '<span class="rail-count" title="' + esc(label) + ' ' + count + ' 个">' + count + '</span></aside>';
}
function renderPicker(){
  if (state.page === 'workspace'){
    return state.pickerCollapsed ? renderPickerRail('网卡', NICS.length) : renderNicPicker();
  }
  if (state.page === 'apps'){
    const running = APPS.filter(a => a.group === 'running').length;
    return state.pickerCollapsed ? renderPickerRail('应用', running) : renderAppPicker();
  }
  return '';
}
function renderNicPicker(){
  const picked = selectedNics();
  const capturing = state.capturing && state.captureMode === 'nic';
  const rows = NICS.map(n => {
    const on = picked.some(x => x.id === n.id);
    const sub = n.ipv4 && n.ipv4 !== '—'
      ? n.ipv4 + (n.mac && n.mac !== '—' ? ' · ' + n.mac : '')
      : (n.desc || n.id);
    const tag = on && picked.length > 1 && picked[picked.length - 1].id === n.id
      ? '<span class="picker-tag">主选</span>'
      : (!n.up ? '<span class="picker-tag off">离线</span>' : '');
    return '<button class="picker-row ' + (on ? 'on' : '') + '" data-act="nic-pick" data-id="' + esc(n.id) + '" title="' + esc(n.name + ' · ' + n.desc + (capturing ? ' · 抓包中可热增删' : '')) + '" aria-pressed="' + on + '">'
      + '<span class="picker-mark">' + (on ? '☑' : '☐') + '</span>'
      + '<span class="picker-body"><span class="picker-name-row">' + ic(n.up ? 'pulse' : 'stop', 11)
      + '<span class="picker-name">' + esc(n.name) + '</span></span>'
      + '<span class="picker-sub">' + esc(sub) + '</span></span>'
      + tag + '</button>';
  }).join('');
  return '<aside class="picker" aria-label="网卡列表">'
    + pickerHeader('网卡列表', NICS.length + ' 张')
    + '<div class="picker-list" data-scroll="picker">' + (rows || '<div class="picker-empty">未发现可抓包接口（需要 Npcap + 管理员权限）</div>') + '</div>'
    + '</aside>';
}
function renderAppPicker(){
  const running = APPS.filter(a => a.group === 'running');
  const q = state.pickerQuery.trim().toLowerCase();
  const matched = running.filter(a => !q || a.name.toLowerCase().includes(q) || a.id.includes(q)
    || (a.detail || '').toLowerCase().includes(q) || (a.instances || '').toLowerCase().includes(q) || (a.path || '').toLowerCase().includes(q));
  const ordered = matched.slice().sort((a, b) => (state.selectedApps.includes(b.id) ? 1 : 0) - (state.selectedApps.includes(a.id) ? 1 : 0));
  const rows = ordered.map(a => {
    const on = state.selectedApps.includes(a.id);
    return '<button class="picker-row ' + (on ? 'on' : '') + '" data-act="toggle-app" data-app="' + esc(a.id) + '" aria-pressed="' + on + '" title="' + esc(a.name + ' · ' + a.detail + (a.path ? ' · ' + a.path : '')) + '">'
      + '<span class="picker-mark">' + (on ? '☑' : '☐') + '</span>'
      + '<span class="picker-body"><span class="picker-name-row">'
      + '<span class="picker-name">' + esc(a.name) + '</span>'
      + '<span class="picker-pid">PID ' + a.pid + '</span></span>'
      + '<span class="picker-sub">' + esc(a.instances + ' · ' + a.detail) + '</span></span>'
      + '</button>';
  }).join('');
  const empty = running.length === 0 ? '未发现运行中应用（可点「刷新」）' : '没有匹配「' + esc(state.pickerQuery.trim()) + '」的应用';
  return '<aside class="picker" aria-label="应用列表">'
    + pickerHeader('应用列表', '运行中 ' + running.length + ' 个',
        '<button class="picker-ico" data-act="open-dialog" data-dialog="procs" title="获取系统进程：选择更多程序" aria-label="获取系统进程">' + ic('plus', 13) + '</button>')
    + '<div class="picker-search"><label class="search-field">' + ic('search', 13)
    + '<input data-role="picker-search" data-focus="picker-search" type="text" placeholder="搜索应用名 / PID / 路径" value="' + esc(state.pickerQuery) + '" autocomplete="off" aria-label="搜索应用"></label></div>'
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
/* v3.14：表格空态统一块（图标 + 说明），替代裸文字行 */
function emptyCell(colspan, text){
  return '<tr><td colspan="' + colspan + '" class="empty-row"><div class="empty-box">' + ic('search', 20) + '<span>' + esc(text) + '</span></div></td></tr>';
}
const TABLE_COLS = {
  'nic-packet': [50, 92, 132, 124, 56, 132, 124, 56, 58, 52, 220, 52],
  'nic-flow': [168, 168, 96, 96, 64, 56, 88, 220],
  'nic-stats': [44, 240, 70, 84, 220],
  'nic-process': [120, 260, 64, 84, 56, 180],
  'txn-req-app': [42, 76, 104, 46, 48, 58, 220, 52, 50, 44],
  'txn-req-web': [42, 72, 92, 46, 56, 236, 50, 48, 54, 42],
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
      + '<td class="c-seq">' + p.seq + (p.bookmark ? ' <span class="bm-tag" title="已加书签">★</span>' : '') + '</td>'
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
    + '<tbody>' + (rows || emptyCell(12, '当前分类无匹配包（分类只影响显示，不丢包）')) + '</tbody></table></div>';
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
    + '<tbody>' + (rows || emptyCell(8, '当前分类无会话')) + '</tbody></table></div>';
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
    + '<tbody>' + (rows || emptyCell(5, '当前筛选无数据')) + '</tbody></table></div>';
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
    + '<tbody>' + (rows || emptyCell(6, '当前筛选无进程流量')) + '</tbody></table>'
    + '<div class="nic-hint">进程归属来自 §21 的 PID / 套接字证据：路径用于核对是否为目标进程，无归属证据的流量归入「未知」。</div></div>';
}
/* ============ v3.12：网卡工作台 easytshark 布局 ============
 * 左侧分组导航（数据包 / 通信会话 / 进程分析 / 统计分析）+ 过滤表达式与「查找」+
 * 数据包表（序号 / 时间 / 源 IP + 归属地 / 源端口 / 目的 IP + 归属地 / 目的端口 / 协议 / 长度 / 信息）+
 * 分页条 + 底部协议解析树与 Hex/ASCII 字节面板；右侧功能坞改为可收起抽屉（菜单选面板时展开）。 */
function nicPager(slice, act, role){
  const page = slice.page, pages = slice.pages, total = slice.total, per = slice.per;
  const action = act || 'nic-page', roleName = role || 'nic-pagesize';
  const nums = [];
  const push = n => { if (n >= 1 && n <= pages && nums.indexOf(n) < 0) nums.push(n); };
  push(1);
  for (let n = page - 1; n <= page + 1; n++) push(n);
  push(pages);
  nums.sort((x, y) => x - y);
  let pageBtns = '';
  nums.forEach((n, i) => {
    if (i && n - nums[i - 1] > 1) pageBtns += '<span class="pg-gap">…</span>';
    pageBtns += '<button class="pg' + (n === page ? ' on' : '') + '" data-act="' + action + '" data-value="' + n + '">' + n + '</button>';
  });
  return '<div class="et-pager">'
    + '<span class="pg-total">共 <b>' + total + '</b> 条 · 第 ' + page + ' / ' + pages + ' 页</span>'
    + '<button class="pg" data-act="' + action + '" data-value="' + Math.max(1, page - 1) + '" ' + (page <= 1 ? 'disabled' : '') + ' aria-label="上一页">‹</button>'
    + pageBtns
    + '<button class="pg" data-act="' + action + '" data-value="' + Math.min(pages, page + 1) + '" ' + (page >= pages ? 'disabled' : '') + ' aria-label="下一页">›</button>'
    + '<span class="pg-size">每页 <select data-role="' + roleName + '" aria-label="每页条数">'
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
  if (layers.indexOf('TCP') >= 0){
    const sr = typeof tcpSeqRowOf === 'function' ? tcpSeqRowOf(pkt) : null;
    const tcpFields = [['源端口', a.port], ['目的端口', b.port]];
    if (sr){
      /* v3.22：TCP 节点补相对序号 / 确认号 / 窗口 / 序列标记，与右侧 TCP 序列表同源 */
      tcpFields.push(['相对序号', String(sr.relSeq)], ['相对确认号', String(sr.relAck)], ['标志', sr.flags]);
      tcpFields.push(['窗口', sr.win + (sr.marks.some(m => m.k === 'zero') ? '（零窗口）' : '')]);
      tcpFields.push(['载荷长度', sr.payload + ' B'], ['序列标记', sr.markText]);
    } else {
      tcpFields.push(['标志', 'PSH, ACK'], ['载荷长度', Math.max(0, pkt.len - 40) + ' B']);
    }
    html += node('TCP 传输控制协议', tcpFields);
  }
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
  /* v3.22：底部面板右侧可在「字节」与「TCP 序列表」之间切换（默认字节，保持原布局） */
  const pane = state.nicInspectPane === 'seq' ? 'seq' : 'hex';
  const panes = '<span class="ei-panes" role="group" aria-label="底部面板右侧内容">'
    + '<button class="ei-mini ' + (pane === 'hex' ? 'on' : '') + '" data-act="nic-inspect-pane" data-value="hex" title="右侧显示原始帧十六进制与文本">字节</button>'
    + '<button class="ei-mini ' + (pane === 'seq' ? 'on' : '') + '" data-act="nic-inspect-pane" data-value="seq" title="右侧显示当前包所在流的 TCP 序列表（相对序号 / 重传 / 乱序 / 零窗口）">序列表</button></span>';
  return '<div class="et-inspect">'
    + '<div class="et-inspect-head"><b>协议解析 · 包 #' + pkt.seq + '</b>' + ntag(nicMainProto(pkt))
    + '<span class="ei-hint">' + esc(pkt.src) + ' → ' + esc(pkt.dst) + ' · ' + pkt.len + ' B · 原始帧前 ' + Math.min(view.data.length, 128) + ' 字节</span>'
    + panes
    + '<button class="ei-toggle" data-act="nic-inspect-toggle" title="收起协议解析面板">▾ 收起</button></div>'
    + '<div class="et-inspect-body">'
    + '<div class="pt-tree" data-scroll="ptree">' + nicProtoTree(pkt) + '</div>'
    + (pane === 'seq'
        ? '<div class="eth-pane seq-pane" data-scroll="seqpane">' + tcpSeqTable(pkt) + '</div>'
        : '<div class="eth-pane" data-scroll="hexmini">' + nicHexRows(view, 128) + '</div>')
    + '</div></div>';
}
/* v3.13：应用 / Web 底部请求详情面板（对齐网卡底部协议解析面板）——
 * 左侧字段树（请求行 / 进程归属 / 访问地址），右侧等宽摘要；收起后列表更宽。 */
function renderTxnInspect(mode){
  if (!state.txnInspect) return '';
  const p = PACKETS.find(x => x.seq === state.detailId);
  if (!p){
    return '<div class="et-inspect txn-inspect"><div class="et-inspect-head"><b>请求详情</b><span class="ei-hint">选择一条请求查看字段与处理结果</span>'
      + '<button class="ei-toggle" data-act="txn-inspect-toggle" title="收起详情面板">▾ 收起</button></div>'
      + '<div class="eth-empty">未选择请求</div></div>';
  }
  const appMode = mode === 'app';
  const app = appOf(p);
  const node = (label, fields) => '<div class="pt-node"><div class="pt-head"><span class="pt-caret">▾</span><b>' + esc(label) + '</b></div><div class="pt-fields">'
    + fields.map(f => '<div class="pt-f"><span>' + esc(f[0]) + '</span><em title="' + esc(f[1]) + '">' + esc(f[1]) + '</em></div>').join('') + '</div></div>';
  const tree = node('请求行', [['序号', '#' + p.seq], ['时间', p.time], ['方法 / 协议', p.method + ' · ' + p.proto], ['处理结果', (PKT_STATUS[p.status] || {}).label || p.status], ['数据长度', p.len + ' B']])
    + node(appMode ? '进程归属' : '来源与加密', appMode
      ? [['进程', app.name], ['PID', String(app.pid || '—')], ['路径', app.path || '—'], ['归属', OWNER_LABEL[p.owner] || p.owner]]
      : [['来源', p.src], ['加密状态', txnCrypto(p).label], ['归属', OWNER_LABEL[p.owner] || p.owner], ['协议栈', p.stack]])
    + node('访问地址', [['主机', pktHost(p)], ['路径', pktPath(p)], ['完整 URL', p.url]]);
  const lines = [
    ['请求', p.method + ' ' + p.url],
    ['Host', pktHost(p)],
    ['协议', p.proto + '  ·  ' + p.stack],
    ['状态', ((PKT_STATUS[p.status] || {}).label || p.status) + (txnNote(p) ? ' · ' + txnNote(p) : '')],
    ['归属', (OWNER_LABEL[p.owner] || p.owner) + (appMode && app.pid ? '  ·  PID ' + app.pid : '')],
    ['长度', p.len + ' B  ·  ' + p.time]
  ];
  const pane = lines.map(([k, v]) => '<div class="eth-row"><span class="eth-off">' + esc(k) + '</span><span class="eth-hex" style="font-family:var(--font-ui)">' + esc(v) + '</span></div>').join('');
  return '<div class="et-inspect txn-inspect">'
    + '<div class="et-inspect-head"><b>请求详情 · #' + p.seq + '</b>' + ntag(p.proto)
    + '<span class="ei-hint">' + esc(p.method + ' ' + p.url) + '</span>'
    + '<button class="ei-toggle" data-act="txn-inspect-toggle" title="收起详情面板">▾ 收起</button></div>'
    + '<div class="et-inspect-body"><div class="pt-tree" data-scroll="txnptree">' + tree + '</div>'
    + '<div class="eth-pane" data-scroll="txninfo">' + pane + '</div></div></div>';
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
/* v3.13：请求列表字段优化（对齐网卡数据包表的信息密度，但更简洁）——
 * 序号 / 时间 / 进程（图标 + 名称，悬停显示 PID 与路径）/ 方法（彩色标签）/ 协议 /
 * 访问地址（主机加粗 + 路径弱化）/ 状态 / 大小 / 加密（Web）/ 备注；归属质量放在详情面板与「按应用」视图，列表只留定位与判断所需字段（v3.13 收窄列宽，1600 视口下不横向滚动）。 */
function methodTag(m){
  if (!m || m === '—') return '<span class="dash">—</span>';
  const c = String(m).toLowerCase().replace(/[^a-z]/g, '');
  return '<span class="mtag mt-' + c + '">' + esc(m) + '</span>';
}
function txnReqTable(mode, list){
  const appMode = mode === 'app';
  const rows = list.map(p => {
    const on = state.detailOpen && state.detailId === p.seq;
    const note = txnNote(p);
    const app = appOf(p);
    return '<tr class="pkt-row ' + (on ? 'on ' : '') + (p.late ? 'late ' : '') + (p.status === 'blocked' ? 'bad' : '') + '" data-act="select-packet" data-id="' + p.seq + '" tabindex="0">'
      + '<td class="c-seq">' + p.seq + (p.bookmark ? ' <span class="bm-tag" title="已加书签">★</span>' : '') + '</td>'
      + '<td class="c-time">' + esc(p.time) + '</td>'
      + (appMode
        ? '<td class="c-app" title="' + esc(app.name + (app.pid ? ' · PID ' + app.pid : '') + (app.path ? ' · ' + app.path : '')) + '">' + appIco(app, 'sm') + '<span class="c-app-name">' + esc(app.name) + '</span></td>'
          + '<td class="c-pid">' + (app.pid ? app.pid : '<span class="dash">—</span>') + '</td>'
        : '<td class="c-flow" title="' + esc(p.src) + '">' + esc(p.src) + '</td>')
      + '<td class="c-method">' + methodTag(p.method) + '</td>'
      + '<td>' + ntag(p.proto) + '</td>'
      + '<td class="c-url" title="' + esc(p.url) + '"><b>' + esc(pktHost(p)) + '</b><span class="c-path">' + esc(pktPath(p)) + '</span></td>'
      + '<td>' + stTag(p.status) + '</td>'
      + '<td class="c-len">' + p.len + '</td>'
      + (appMode ? '' : '<td>' + cryptoTag(p) + '</td>')
      + '<td>' + (note ? '<span class="note-tag">' + note + '</span>' : '<span class="dash">—</span>') + '</td>'
      + '</tr>';
  }).join('');
  const key = appMode ? 'txn-req-app' : 'txn-req-web';
  const head = appMode
    ? ['序号', '时间', '进程', 'PID', '方法', '协议', '访问地址', '状态', ['大小', 'c-len'], '备注']
    : ['序号', '时间', '来源', '方法', '协议', '访问地址', '状态', ['大小', 'c-len'], '加密', '备注'];
  return '<div class="pkt-list" data-scroll="txn">' + tableOpen(key) + tableColgroup(key) + tableThead(key, head) + '<tbody>'
    + (rows || emptyCell(10, '当前分类无匹配请求（分类只影响显示，不丢包）'))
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
    + '<tbody>' + (rows || emptyCell(appMode ? 8 : 7, '当前筛选无会话')) + '</tbody></table></div>';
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
    + '<tbody>' + (rows || emptyCell(5, '当前筛选无数据')) + '</tbody></table></div>';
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
    + '<tbody>' + (rows || emptyCell(6, '没有拦截 / 修改的记录（规则开关见「' + (appMode ? '拦截器' : '断点') + '」面板）')) + '</tbody></table>'
    + '<div class="nic-hint">' + (appMode
      ? '拦截与修改是 FatbeansCreater 的核心改写路径：命中拦截规则的事务停在这里等待放行，被修改的事务标注处理结果并可回放。'
      : '断点与改写是 Reqable 的核心调试路径：命中断点的事务在这里排队，修改后放行；未命中的请求不会进入本视图。')
    + '</div></div>';
}
function renderTxnWs(mode){
  /* v3.13：应用 / Web 工作台对齐网卡（easytshark 风格）——
   * 左侧分组导航（请求分类 / 会话 / 统计分析 / 拦截改写）+ 过滤表达式与「查找」+
   * 请求列表（分页 + 可调列宽）+ 底部请求详情面板 + 可收起右侧功能坞；
   * 快捷表达式 chips（GET / POST / HTTPS / WS / 已拦截 …）与列表筛选条共用 txnQuery。 */
  const appMode = mode === 'app';
  const base = txnQueryFilter(mode, workPkts(), state.txnQuery);
  const view = state.wsView[mode] || 'req';
  const navDefs = TXN_NAV[mode] || [];
  const subs = (TXN_SUBS[mode] || {})[view] || [];
  let tab = state.wsTab[mode] || 'all';
  if (subs.length && !subs.some(s => s[0] === tab)) tab = (view === 'req' || view === 'block' ? 'all' : subs[0][0]);
  if (!subs.length) tab = 'all';
  const batch = state.listTab === 'batch';
  const navCount = it => {
    if (it.view === 'req') return txnFilter(mode, base, it.tab).length;
    if (it.view === 'group') return txnGroups(mode, txnFilter(mode, base, it.tab)).length;
    if (it.view === 'stats') return txnStats(it.tab, base).length;
    if (it.view === 'block') return txnBlock(base).length;
    return null;
  };
  const nav = '<aside class="et-nav" aria-label="' + (appMode ? '应用抓包分类' : 'Web 抓包分类') + '">' + navDefs.map(g =>
    '<div class="et-group"><div class="et-cap">' + esc(g.title) + '</div>'
    + g.items.map(it => {
      const n = navCount(it);
      const on = view === it.view && tab === it.tab && !batch;
      return '<button class="et-item ' + (on ? 'on ' : '') + (n === 0 ? 'zero' : '') + '" data-act="txn-nav" data-view="' + it.view + '" data-tab="' + it.tab + '" title="' + esc(it.label) + '">'
        + '<span>' + esc(it.label) + '</span>' + (n == null ? '' : '<span class="n">' + n + '</span>') + '</button>';
    }).join('') + '</div>').join('') + '</aside>';
  const chips = appMode
    ? [['GET', 'method == GET'], ['POST', 'method == POST'], ['HTTPS', 'https'], ['WS', 'ws'], ['已拦截', 'status == blocked'], ['已修改', 'status == modified']]
    : [['HTTP/1.1', 'http1'], ['HTTP/2', 'http2'], ['WS', 'ws'], ['隧道', 'tunnel'], ['已拦截', 'status == blocked']];
  const curQ = state.txnQuery.trim();
  const query = '<div class="et-query">'
    + '<span class="eq-ico">' + ic('search', 13) + '</span>'
    + '<input class="eq-input" data-role="txn-query" data-focus="txn-query" type="text" spellcheck="false" autocomplete="off" placeholder="' + (appMode ? '过滤表达式：method == POST · host contains api.weixin.qq.com · status == blocked · pid == 7312 …' : '过滤表达式：http2 · host contains api.weixin.qq.com · method == GET · tunnel …') + '" value="' + esc(state.txnQuery) + '" aria-label="过滤表达式">'
    + '<button class="eq-find" data-act="txn-find">查找</button>'
    + (curQ ? '<button class="eq-clear" data-act="txn-query-clear" title="清空过滤表达式" aria-label="清空过滤表达式">' + ic('x', 11) + '</button>' : '')
    + '<span class="eq-quick">' + chips.map(([label, expr]) =>
        '<button class="eq-chip ' + (curQ.toLowerCase() === expr.toLowerCase() ? 'on' : '') + '" data-act="txn-query-chip" data-value="' + esc(expr) + '">' + esc(label) + '</button>').join('') + '</span>'
    + '<span class="eq-count">共 <b>' + base.length + '</b> 条</span>'
    + '<button class="eq-toolbtn ' + (batch ? 'on' : '') + '" data-act="txn-batch" title="批量解码：勾选包后显示 Hex / 文本预览">' + ic('cube', 11) + '<span>批量解码</span></button>'
    + '<button class="eq-toolbtn" data-act="dock-open" title="打开工具面板（功能坞）">' + ic('sliders', 11) + '<span>工具</span></button>'
    + '</div>';
  let body = '', foot = '', inspect = '';
  if (batch){
    body = renderBatchView(base);
    foot = '<div class="et-foot"><span class="pg-total">共 <b>' + base.length + '</b> 条可解码</span><span class="pg-size">仅处理勾选包 · 单行失败只在该行标注</span></div>';
  } else if (view === 'group'){
    const rows = txnFilter(mode, base, tab);
    body = txnGroupTable(mode, rows);
    foot = '<div class="et-foot"><span class="pg-total">共 <b>' + txnGroups(mode, rows).length + '</b> 条' + (appMode ? '应用' : '域名') + '会话</span><span class="pg-size">聚合键 = ' + (appMode ? '进程 PID / 归属' : '主机名（域名）') + '</span></div>';
  } else if (view === 'stats'){
    body = txnStatsTable(tab, base);
    foot = '<div class="et-foot"><span class="pg-total">共 <b>' + txnStats(tab, base).length + '</b> 项统计</span><span class="pg-size">占比按请求数计算 · 合计恒等于全量</span></div>';
  } else if (view === 'block'){
    body = txnBlockTable(mode, base);
    foot = '<div class="et-foot"><span class="pg-total">共 <b>' + txnBlock(base).length + '</b> 条待处理记录</span><span class="pg-size">只列非「放行」事务</span></div>';
  } else {
    const rows = txnFilter(mode, base, tab);
    const slice = nicPageSlice(rows, state.txnPage, state.txnPageSize);
    body = txnReqTable(mode, slice.rows);
    foot = '<div class="et-foot">' + nicPager(slice, 'txn-page', 'txn-pagesize')
      + '<button class="ei-mini ' + (state.txnInspect ? 'on' : '') + '" data-act="txn-inspect-toggle" title="显示 / 收起底部请求详情面板">' + ic('cube', 11) + '<span>详情面板</span></button></div>';
    inspect = renderTxnInspect(mode);
  }
  const selPkt = state.detailOpen && state.detailId != null ? PACKETS.find(p => p.seq === state.detailId) : null;
  const listFilter = curQ
    ? '<div class="fb-listfilter"><span class="lf-cap">列表筛选</span><button class="lf-chip" data-act="txn-query-clear" title="点击移除该筛选条件">' + esc(curQ) + ic('x', 9) + '</button><button class="lf-clear" data-act="txn-query-clear">清空</button><span class="lf-right">已选中 <b>' + (selPkt ? selPkt.len : 0) + '</b> 字节</span></div>'
    : '';
  return '<div class="ws ws-nic ws-txn' + (state.dockOpen ? ' dock-open' : '') + '">'
    + nav + '<div class="et-main">' + query + '<div class="et-body">' + body + '</div>' + foot + inspect + listFilter + '</div>'
    + (state.dockOpen ? renderDock(true) : '')
    + '</div>';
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
    + '<tbody>' + (rows || emptyCell(5, '勾选左侧包后这里显示解码结果')) + '</tbody></table>'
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
    + tcpSeqTable(pkt)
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
   * v3.13：顶栏合并（会话 + 目标摘要 + 图标入口）+ 单行主工具栏；三页统一「左侧分类导航 + 过滤表达式 + 分页 + 底部详情面板」结构；
   * 右侧功能坞为可收起抽屉（默认收起，点工具栏「工具」或面板菜单展开）。 */
  const content = state.page === 'diag' ? renderDiagDesktop() : state.page === 'wechat' ? renderWechatDesktop() : renderWsDesktop();
  const overlay = state.appPicker ? renderPickerDialog() : '';
  const svc = (k, label) => '<button class="sb-svc ' + (state.services[k] ? 'on' : '') + '" data-act="svc-toggle" data-svc="' + k + '" title="' + esc(label) + '：点击启停（二次确认）"><i class="d"></i>' + esc(label) + '</button>';
  const isCapPage = state.page === 'workspace' || state.page === 'apps' || state.page === 'web';
  const chrome = isCapPage ? renderTopBar() + renderToolbar() : '';
  /* v3.10：网卡 / 应用页在工作台左侧加选择列表（列表选择替代目标条横向 chips）；v3.13：折叠后保留细轨可一键展开 */
  const hasPicker = state.page === 'workspace' || state.page === 'apps';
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
  if (state.winClosed){
    /* v3.17：关闭态占位（数据仍在本地），点按钮即可重新打开 */
    return '<div class="deck deck-desktop"><div class="win-closed">'
      + '<span class="app-mark">N</span>'
      + '<b>NetLens 已关闭</b>'
      + '<p>关闭只影响这一屏的演示窗口：会话、包与配置仍在本地库，重新打开即可继续。</p>'
      + '<button class="btn primary" data-act="win-restore">重新打开 NetLens</button>'
      + '</div></div>';
  }
  const winCls = 'win win-' + state.platform + (state.winMax ? ' win-max' : '') + (state.winMin ? ' win-min' : '');
  const body = state.winMin
    ? '<div class="win-min-hint"><span>已最小化 · 采集' + (state.capturing ? '继续中' : '已停止') + '</span>'
      + '<button class="btn" data-act="win-restore">还原窗口</button></div>'
    : '<div class="win-body">' + renderSide()
      + '<section class="main">' + chrome
      + '<div class="main-content">' + pageContent + '</div></section></div>'
      + sb
      + overlay
      + renderCmdk()
      + renderDialogs()
      + renderBinaryViewerDesktop()
      + renderContextMenuDesktop();
  return '<div class="deck deck-desktop' + (state.winMax ? ' deck-max' : '') + '">'
    + '<div class="' + winCls + '">'
    + renderTitlebar()
    + body
    + '</div></div>';
}
/* v3.0 对话框：捕获配置 / 代理服务器 / 二级代理 / 关于 */
