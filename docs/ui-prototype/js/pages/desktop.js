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

/* v3.3：目标条按通道切换——网卡=接口 chips，应用=进程 chips，Web=代理监听/解密/CA */
function renderTargetBar(){
  if (state.captureMode === 'nic'){
    const n = curNic();
    const chips = NICS.map(x => '<button class="chip ' + (x.id === state.nicId ? 'on' : '') + '" data-act="nic-select" data-id="' + x.id + '">'
      + ic(x.up ? 'pulse' : 'stop', 11) + '<span>' + esc(x.name) + '</span></button>').join('');
    return '<div class="targetbar">'
      + '<span class="tb-label">网卡</span>'
      + '<div class="tb-chips">' + chips
      + '<button class="chip add" data-act="open-dialog" data-dialog="nic">' + ic('gear', 12) + '<span>捕获过滤…</span></button></div>'
      + '<div class="tb-right">'
      + '<span class="tb-stat">' + esc(n.ipv4) + ' · ' + esc(n.mac) + '</span>'
      + '<span class="tb-stat">混杂 <b>' + (NIC_CFG.promisc ? '开' : '关') + '</b> · BPF <b>' + esc(NIC_CFG.bpf || '无') + '</b></span>'
      + '<span class="search-field">' + ic('search', 13) + '<span>过滤：协议 / 地址 / 端口</span><kbd>Ctrl K</kbd></span>'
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
      + '<span class="search-field">' + ic('search', 13) + '<span>过滤：域名 / 路径 / 状态码</span><kbd>Ctrl K</kbd></span>'
      + '</div></div>';
  }
  const sel = state.selectedApps.map(id => APP_BY_ID[id]).filter(Boolean);
  const chipHtml = sel.map(a => '<span class="chip">' + appIco(a, 'sm') + '<span>' + esc(a.name) + '</span>'
    + '<button class="chip-x" data-act="remove-app" data-app="' + a.id + '" aria-label="移除 ' + esc(a.name) + '">' + ic('x', 10) + '</button></span>').join('');
  return '<div class="targetbar">'
    + '<span class="tb-label">目标应用</span>'
    + '<div class="tb-chips">' + chipHtml
    + '<button class="chip add" data-act="open-picker">' + ic('plus', 12) + '<span>选择应用…</span></button></div>'
    + '<div class="tb-right">'
    + '<span class="tb-stat">精确归属 <b>86%</b> · 未归属 <b>2.1%</b></span>'
    + '<span class="search-field">' + ic('search', 13) + '<span>过滤：协议 / 应用 / 关键词</span><kbd>Ctrl K</kbd></span>'
    + '</div></div>';
}

/* v3.5：并排三窗口已取消——一页一条通道，工具经工具栏二级菜单进右侧功能坞（§29.10） */

/* v3.7：网卡工作台按 easytshark 重组——四视图（数据包 / 通信会话 / 统计分析 / 进程分析），
 * 每个视图带自己的子标签与表格列；右侧功能坞不变（工具仍从菜单栏六分组进入）。 */
const NIC_VIEWS = [['packet','数据包'],['flow','通信会话'],['stats','统计分析'],['process','进程分析']];
const NIC_SUBS = {
  packet: NIC_CATS,
  flow: [['all','全部会话'],['tcp','TCP'],['udp','UDP'],['dns','DNS'],['http','HTTP'],['tls','TLS'],['ssh','SSH']],
  stats: [['ip','IP 统计'],['protocol','协议统计'],['country','国家统计']],
  process: []
};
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
function nicPacketTable(list){
  const rows = list.map(p => {
    const a = parseEndpoint(p.src), b = parseEndpoint(p.dst);
    const ga = ipMeta(a.ip), gb = ipMeta(b.ip);
    const on = state.detailOpen && state.detailId === p.seq;
    const info = nicInfo(p);
    return '<tr class="pkt-row ' + (on ? 'on ' : '') + (p.late ? 'late' : '') + '" data-act="select-packet" data-id="' + p.seq + '" tabindex="0">'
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
  return '<div class="pkt-list" data-scroll="pk"><table class="pkt-table">'
    + '<colgroup><col style="width:64px"><col style="width:124px"><col style="width:92px"><col style="width:44px"><col style="width:124px"><col style="width:92px"><col style="width:44px"><col style="width:52px"><col style="width:44px"><col><col style="width:52px"></colgroup>'
    + '<thead><tr><th>时间</th><th>源 IP</th><th>归属地</th><th>源端口</th><th>目的 IP</th><th>归属地</th><th>目的端口</th><th>协议</th><th class="c-len">大小</th><th>信息</th><th>操作</th></tr></thead>'
    + '<tbody>' + (rows || '<tr><td colspan="11" class="empty-row">当前分类无匹配包（分类只影响显示，不丢包）</td></tr>') + '</tbody></table></div>';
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
  return '<div class="pkt-list" data-scroll="flow"><table class="pkt-table">'
    + '<colgroup><col style="width:168px"><col style="width:168px"><col style="width:96px"><col style="width:96px"><col style="width:64px"><col style="width:56px"><col style="width:88px"><col></colgroup>'
    + '<thead><tr><th>端点 1</th><th>端点 2</th><th>进程</th><th>应用协议</th><th>开始</th><th>持续</th><th class="c-len">包 / 字节</th><th>域名信息</th></tr></thead>'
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
  return '<div class="pkt-list" data-scroll="stats"><table class="pkt-table nic-stat-table">'
    + '<colgroup><col style="width:44px"><col><col style="width:70px"><col style="width:84px"><col style="width:220px"></colgroup>'
    + '<thead><tr><th>#</th><th>' + (dim === 'ip' ? '源 IP' : dim === 'protocol' ? '应用协议' : '对端国家') + '</th><th class="c-len">包数</th><th class="c-len">字节</th><th>占比（按字节）</th></tr></thead>'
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
  return '<div class="pkt-list" data-scroll="proc"><table class="pkt-table">'
    + '<colgroup><col style="width:110px"><col><col style="width:64px"><col style="width:84px"><col style="width:56px"><col style="width:170px"></colgroup>'
    + '<thead><tr><th>进程</th><th>可执行文件</th><th class="c-len">包数</th><th class="c-len">字节</th><th class="c-len">会话</th><th>应用协议</th></tr></thead>'
    + '<tbody>' + (rows || '<tr><td colspan="6" class="empty-row">当前筛选无进程流量</td></tr>') + '</tbody></table>'
    + '<div class="nic-hint">进程归属来自 §21 的 PID / 套接字证据：路径用于核对是否为目标进程，无归属证据的流量归入「未知」。</div></div>';
}
function renderNicWs(){
  const list = workPkts();
  const view = state.nicView || 'packet';
  const subs = NIC_SUBS[view] || [];
  /* 统计视图没有「全部」维度，切进来默认 IP 统计 */
  const fallback = view === 'stats' ? 'ip' : 'all';
  const tab = subs.some(s => s[0] === state.nicTab) ? state.nicTab : fallback;
  const flows = nicFlows(list);
  const num = id => view === 'packet' ? nicFilterCats(list, id).length
    : view === 'flow' ? nicFlowFilter(flows, id).length : 0;
  const viewbar = '<div class="nic-views">' + NIC_VIEWS.map(([v, label]) =>
    '<button class="nv ' + (view === v ? 'on' : '') + '" data-act="nic-view" data-value="' + v + '">' + label + '</button>').join('')
    + '<span class="nic-views-r">已捕获 <b>' + PACKETS.length + '</b> · 会话 <b>' + flows.length + '</b> · ' + esc(curNic().name) + '</span></div>';
  const subline = subs.length ? '<div class="nic-subs">' + subs.map(([id, label]) => {
    const n = view === 'stats' ? null : num(id);
    return '<button class="ns ' + (tab === id ? 'on' : '') + (n === 0 ? ' zero' : '') + '" data-act="nic-tab" data-value="' + id + '">'
      + esc(label) + (n == null ? '' : '<span class="n">' + n + '</span>') + '</button>';
  }).join('') + '</div>' : '';
  const body = view === 'flow' ? nicFlowTable(nicFlowFilter(flows, tab))
    : view === 'stats' ? nicStatsTable(tab, list)
    : view === 'process' ? nicProcessTable(list)
    : nicPacketTable(nicFilterCats(list, tab));
  return '<div class="ws"><div class="ws-left">' + viewbar + subline + body + '</div>' + renderDock() + '</div>';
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
function txnReqTable(mode, list){
  const rows = list.map(p => {
    const on = state.detailOpen && state.detailId === p.seq;
    const tail = '<td class="c-method">' + (p.method === '—' ? '<span class="dash">—</span>' : esc(p.method)) + '</td>'
      + '<td>' + ntag(p.proto) + '</td>'
      + '<td class="c-host" title="' + esc(p.url) + '">' + esc(pktHost(p)) + '</td>'
      + '<td class="c-path" title="' + esc(p.url) + '">' + esc(pktPath(p)) + '</td>'
      + '<td>' + stTag(p.status) + '</td>'
      + '<td class="c-len">' + p.len + '</td>';
    return '<tr class="pkt-row ' + (on ? 'on ' : '') + (p.late ? 'late' : '') + '" data-act="select-packet" data-id="' + p.seq + '" tabindex="0">'
      + '<td class="c-time">' + esc(p.time) + '</td>'
      + (mode === 'app'
        ? '<td class="c-app">' + appIco(appOf(p), 'sm') + '<span class="c-app-name">' + esc(appOf(p).name) + '</span></td>' + tail
          + '<td>' + ownerTag(p.owner) + '</td>'
        : tail + '<td>' + cryptoTag(p) + '</td>')
      + '</tr>';
  }).join('');
  const appMode = mode === 'app';
  const head = appMode
    ? '<thead><tr><th>时间</th><th>进程</th><th>方法</th><th>协议</th><th>主机</th><th>路径</th><th>状态</th><th class="c-len">大小</th><th>归属</th></tr></thead>'
    : '<thead><tr><th>时间</th><th>方法</th><th>协议</th><th>域名</th><th>路径</th><th>状态</th><th class="c-len">大小</th><th>加密</th></tr></thead>';
  const col = appMode
    ? '<colgroup><col style="width:64px"><col style="width:92px"><col style="width:44px"><col style="width:64px"><col style="width:132px"><col><col style="width:60px"><col style="width:44px"><col style="width:54px"></colgroup>'
    : '<colgroup><col style="width:64px"><col style="width:44px"><col style="width:64px"><col style="width:150px"><col><col style="width:60px"><col style="width:44px"><col style="width:56px"></colgroup>';
  return '<div class="pkt-list" data-scroll="txn"><table class="pkt-table">' + col + head + '<tbody>'
    + (rows || '<tr><td colspan="' + (appMode ? 9 : 8) + '" class="empty-row">当前分类无匹配请求（分类只影响显示，不丢包）</td></tr>')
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
  return '<div class="pkt-list" data-scroll="group"><table class="pkt-table">'
    + (appMode
      ? '<colgroup><col style="width:110px"><col style="width:66px"><col style="width:60px"><col style="width:60px"><col style="width:80px"><col style="width:150px"><col style="width:56px"><col></colgroup>'
        + '<thead><tr><th>应用</th><th>状态</th><th class="c-len">请求数</th><th class="c-len">主机数</th><th class="c-len">流量</th><th>协议</th><th>归属</th><th>首末时间</th></tr></thead>'
      : '<colgroup><col style="width:160px"><col style="width:60px"><col style="width:150px"><col style="width:80px"><col><col style="width:86px"><col></colgroup>'
        + '<thead><tr><th>域名</th><th class="c-len">请求数</th><th>协议</th><th class="c-len">流量</th><th>处理结果</th><th>加密</th><th>首末时间</th></tr></thead>')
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
  return '<div class="pkt-list" data-scroll="stats"><table class="pkt-table nic-stat-table">'
    + '<colgroup><col style="width:44px"><col><col style="width:70px"><col style="width:84px"><col style="width:220px"></colgroup>'
    + '<thead><tr><th>#</th><th>' + esc(TXN_STAT_DIM[dim] || dim) + '</th><th class="c-len">请求数</th><th class="c-len">字节</th><th>占比（按请求数）</th></tr></thead>'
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
  return '<div class="pkt-list" data-scroll="block"><table class="pkt-table">'
    + '<colgroup><col style="width:64px"><col style="width:96px"><col style="width:44px"><col><col style="width:64px"><col style="width:44px"></colgroup>'
    + '<thead><tr><th>时间</th><th>进程</th><th>方法</th><th>地址</th><th>处理结果</th><th class="c-len">大小</th></tr></thead>'
    + '<tbody>' + (rows || '<tr><td colspan="6" class="empty-row">没有拦截 / 修改的记录（规则开关见「' + (appMode ? '拦截器' : '断点') + '」面板）</td></tr>') + '</tbody></table>'
    + '<div class="nic-hint">' + (appMode
      ? '拦截与修改是 FatbeansCreater 的核心改写路径：命中拦截规则的事务停在这里等待放行，被修改的事务标注处理结果并可回放。'
      : '断点与改写是 Reqable 的核心调试路径：命中断点的事务在这里排队，修改后放行；未命中的请求不会进入本视图。')
    + '</div></div>';
}
function renderTxnWs(mode){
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
  const viewbar = '<div class="nic-views">' + copy.views.map(([v, label]) =>
    '<button class="nv ' + (view === v && !batch ? 'on' : '') + '" data-act="txn-view" data-value="' + v + '">' + label + '</button>').join('')
    + '<button class="nv-batch ' + (batch ? 'on' : '') + '" data-act="list-tab" data-value="' + (batch ? 'packets' : 'batch') + '" title="勾选包做多协议解码">批量解码</button>'
    + '<span class="nic-views-r">已捕获 <b>' + PACKETS.length + '</b> · ' + copy.group + ' <b>' + groups.length + '</b></span></div>';
  const subline = subs.length ? '<div class="nic-subs">' + subs.map(([id, label]) => {
    const n = view === 'stats' ? null : num(id);
    return '<button class="ns ' + (tab === id ? 'on' : '') + (n === 0 ? ' zero' : '') + '" data-act="txn-tab" data-value="' + id + '">'
      + esc(label) + (n == null ? '' : '<span class="n">' + n + '</span>') + '</button>';
  }).join('') + '</div>' : '';
  const body = batch ? renderBatchView(list)
    : view === 'group' ? txnGroupTable(mode, txnFilter(mode, list, tab))
    : view === 'stats' ? txnStatsTable(tab, list)
    : view === 'block' ? txnBlockTable(mode, list)
    : txnReqTable(mode, txnFilter(mode, list, tab));
  return '<div class="ws"><div class="ws-left">' + viewbar + subline + body + '</div>' + renderDock() + '</div>';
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
  return '<div class="pkt-list" data-scroll="batch"><table class="pkt-table batch-table">'
    + '<thead><tr><th style="width:52px">包</th><th style="width:64px">协议</th><th>Hex 预览</th><th>文本预览</th><th style="width:52px">解码</th></tr></thead>'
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
  /* v3.5：一页一条通道——诊断页无抓包骨架，其余三页都是「单窗工作台 + 工具二级菜单」；v3.9 微信与小程序页为独立页面（自带环境条） */
  const content = state.page === 'diag' ? renderDiagDesktop() : state.page === 'wechat' ? renderWechatDesktop() : renderWsDesktop();
  const overlay = state.appPicker ? renderPickerDialog() : '';
  const blocked = PACKETS.filter(p => p.status === 'blocked').length;
  const modified = PACKETS.filter(p => p.status === 'modified').length;
  const sent = PACKETS.filter(p => p.status === 'sent').length;
  const svc = (k, label) => '<button class="sb-svc ' + (state.services[k] ? 'on' : '') + '" data-act="svc-toggle" data-svc="' + k + '" title="' + esc(label) + '：点击启停（二次确认）"><i class="d"></i>' + esc(label) + '</button>';
  const chrome = (state.page === 'diag' || state.page === 'wechat') ? '' : renderSessBar() + renderTargetBar() + renderToolbar() + renderMenuBar() + renderFilterbar();
  return '<div class="deck deck-desktop">'
    + '<div class="win win-' + state.platform + '">'
    + renderTitlebar()
    + '<div class="win-body">' + renderSide()
    + '<section class="main">' + chrome
    + '<div class="main-content">' + content + '</div></section></div>'
    + '<div class="statusbar">'
    + '<span class="live ' + (state.capturing ? '' : 'off') + '"></span><span>' + (state.capturing ? '抓包中' : '已停止') + ' · ' + esc(MODE_LABEL[state.captureMode]) + '通道 · ' + esc(m.capture) + '</span>'
    + '<span>' + esc(channelStatusText()) + '</span>'
    + '<span><b>' + PACKETS.length.toLocaleString('en-US') + '</b> 已捕获</span><span>显示 <b>' + workPkts().length + '</b></span>'
    + '<span>拦截 <b>' + blocked + '</b></span><span>修改 <b>' + modified + '</b></span><span>已发 <b>' + sent + '</b></span>'
    + '<span class="sb-r">' + svc('proxy','代理') + svc('api','API') + svc('webhook','WebHook') + svc('mcp','MCP') + '</span>'
    + '</div>'
    + overlay
    + renderDialogs()
    + renderBinaryViewerDesktop()
    + renderContextMenuDesktop()
    + '</div></div>';
}
/* v3.0 对话框：捕获配置 / 代理服务器 / 二级代理 / 关于 */
