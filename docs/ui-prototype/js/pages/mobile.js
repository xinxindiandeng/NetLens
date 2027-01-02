/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 移动端渲染：状态卡、包卡片、FAB、Tabbar、工具页、面板、抽屉
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 9. 移动端渲染
 * ========================================================================= */
function statusIcons(){
  return '<svg width="54" height="14" viewBox="0 0 54 14" fill="none" aria-hidden="true">'
    + '<rect x="1" y="9" width="3" height="4" rx="0.8" fill="currentColor"/>'
    + '<rect x="5.5" y="7" width="3" height="6" rx="0.8" fill="currentColor"/>'
    + '<rect x="10" y="4.5" width="3" height="8.5" rx="0.8" fill="currentColor"/>'
    + '<rect x="14.5" y="2" width="3" height="11" rx="0.8" fill="currentColor"/>'
    + '<path d="M23 5.6a6.6 6.6 0 0 1 8.4 0M24.9 8a4 4 0 0 1 4.6 0M26.9 10.3a1.6 1.6 0 0 1 1.6 0" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/>'
    + '<rect x="36" y="2.5" width="15" height="9" rx="2.5" stroke="currentColor" stroke-width="1.2"/>'
    + '<rect x="38" y="4.5" width="9.5" height="5" rx="1.2" fill="currentColor"/>'
    + '<path d="M52.4 5.4v3.2a1.8 1.8 0 0 0 0-3.2z" fill="currentColor"/>'
    + '</svg>';
}
function renderStatusCard(){
  const on = state.capturing;
  /* iOS 无 FAB，由状态卡按钮承载开始/停止；Android 与鸿蒙由 FAB 承载，状态卡仅展示状态与计时 */
  const toggleBtn = state.platform === 'ios'
    ? '<button class="pill-btn ' + (on ? '' : 'primary') + '" data-act="toggle-capture">' + (on ? '停止抓包' : '开始抓包') + '</button>'
    : '';
  return '<section class="m-statuscard">'
    + '<div class="sc-top"><span class="sc-state"><i class="live ' + (on ? '' : 'off') + '"></i>' + (on ? '抓包中' : '已停止') + '</span>'
    + '<span class="sc-timer">00:42</span>' + toggleBtn + '</div>'
    + '<div class="sc-stats">'
    + '<div><b>1,284</b><span>包</span></div>'
    + '<div><b>' + (on ? '186 KB/s' : '0 KB/s') + '</b><span>速率</span></div>'
    + '<div><b>2.1%</b><span>未归属</span></div>'
    + '</div></section>';
}
function renderMobileChips(){
  const sel = state.selectedApps.map(id => APP_BY_ID[id]).filter(Boolean);
  return '<div class="m-chips">'
    + sel.map(a => '<span class="chip">' + appIco(a, 'sm') + '<span>' + esc(a.name) + '</span>'
      + '<button class="chip-x" data-act="remove-app" data-app="' + a.id + '" aria-label="移除 ' + esc(a.name) + '">' + ic('x', 11) + '</button></span>').join('')
    + '<button class="chip add" data-act="page" data-value="apps">' + ic('plus', 13) + '<span>添加应用</span></button>'
    + '</div>';
}
function renderPktCard(pkt){
  const app = appOf(pkt);
  const on = state.detailOpen && state.detailId === pkt.seq;
  return '<button class="pkt-card ' + (on ? 'on' : '') + '" data-act="select-packet" data-id="' + pkt.seq + '">'
    + '<div class="pc-top"><span class="pc-seq">#' + pkt.seq + (pkt.bookmark ? ' <span class="bm-tag" title="已加书签">★</span>' : '') + '</span>' + appIco(app, 'sm')
    + '<span class="pc-app">' + esc(app.name) + '</span>'
    + (pkt.late ? '<span class="late-tag">迟到</span>' : '')
    + '<span class="proto">' + esc(pkt.proto) + '</span></div>'
    + '<div class="pc-bottom"><span class="pc-flow">' + esc(pkt.src) + ' → ' + esc(pkt.dst) + '</span>'
    + '<span class="pc-len">' + fmtLen(pkt.len) + '</span>' + ownerBadge(pkt.owner) + '</div>'
    + '</button>';
}
function renderFab(){
  const p = state.platform;
  if (p === 'ios') return '';
  const on = state.capturing;
  if (p === 'harmonyos'){
    return '<button class="fab fab-hm" data-act="toggle-capture">' + ic(on ? 'stop' : 'play', 16) + '<span>' + (on ? '停止抓包' : '开始抓包') + '</span></button>';
  }
  return '<button class="fab fab-m3" data-act="toggle-capture" aria-label="' + (on ? '停止抓包' : '开始抓包') + '">' + ic(on ? 'stop' : 'play', 22) + '</button>';
}
function renderWsMobile(){
  const p = state.platform;
  const top = p === 'ios'
    ? '<div class="ios-bigtitle"><h1>抓包</h1><div class="ios-top-actions">'
      + '<button class="ios-circle-btn" data-act="page" data-value="apps" aria-label="选择应用">' + ic('plus', 18) + '</button>'
      + '<button class="ios-circle-btn" data-act="m-search" aria-label="搜索">' + ic('search', 17) + '</button>'
      + '</div></div>'
      + '<div class="ios-seg">'
      + ownerSeg('all', '全部') + ownerSeg('owned', '已归属') + ownerSeg('unowned', '未归属') + '</div>'
      + renderStatusCard()
    : '<header class="m-topbar"><div class="m-title">' + (p === 'harmonyos' ? '抓包工作台' : 'NetLens') + '</div>'
      + '<div class="m-actions">'
      + '<button class="m-iconbtn" data-act="m-search" aria-label="搜索">' + ic('search', 19) + '</button>'
      + '<button class="m-iconbtn" data-act="m-more" aria-label="更多">' + ic('more', 19) + '</button>'
      + '</div></header>'
      + renderStatusCard();
  return '<div class="m-scroll" data-scroll="m">'
    + top
    + renderMobileSearch()
    + '<div class="m-toolbar">'
    + '<button class="chip" data-act="open-dialog" data-dialog="capture">' + ic('gear', 12) + '配置</button>'
    + '<button class="chip" data-act="breakpoint">' + ic('sliders', 12) + '断点：' + (state.breakpoint === 'off' ? '关' : state.breakpoint === 'all' ? '全部' : 'HTTP') + '</button>'
    + '<button class="chip" data-act="capture-clear">' + ic('x', 12) + '清空</button>'
    + '<button class="chip" data-act="page" data-value="tools">' + ic('gear', 12) + '工具箱</button>'
    + '</div>'
    + renderMobileChips()
    + '<div class="m-cards">' + (mobilePkts().map(renderPktCard).join('') || '<div class="m-empty">没有匹配的包：清空搜索或切回「全部」</div>') + '</div>'
    + '<div class="m-footnote">按序号保序提交 · 迟到包追加尾部不重排 · 未归属率 2.1% · 显示 ' + mobilePkts().length + ' / ' + PACKETS.length + ' 条</div>'
    + '</div>'
    + renderMobileMore()
    + renderFab();
}
/* v3.17：移动端搜索条（展开后在列表上方过滤；同一入口再点收起并清空） */
function renderMobileSearch(){
  if (!state.mSearch) return '';
  return '<div class="m-search-bar">' + ic('search', 14)
    + '<input class="inp" data-role="m-query" value="' + esc(state.mQuery) + '" placeholder="搜索序号 / 协议 / URL / 应用" aria-label="搜索包">'
    + '<button class="chip" data-act="m-search">取消</button></div>';
}
/* v3.17：移动端「更多操作」动作表（导出诊断快照为真实下载，其余等价于桌面入口） */
function renderMobileMore(){
  if (!state.mMore) return '';
  return '<div class="m-sheet-mask" data-act="m-more-close"></div>'
    + '<section class="m-sheet" role="dialog" aria-modal="true" aria-label="更多操作">'
    + '<div class="grabber"></div>'
    + '<div class="ms-head"><h3>更多操作</h3><button class="m-iconbtn" data-act="m-more-close" aria-label="关闭">' + ic('x', 19) + '</button></div>'
    + '<div class="ms-list">'
    + '<button class="sheet-row" data-act="export-diag">' + ic('share', 18) + '<span>导出诊断快照（JSON）</span></button>'
    + '<button class="sheet-row" data-act="export-har">' + ic('cube', 18) + '<span>导出当前过滤为 HAR</span></button>'
    + '<button class="sheet-row" data-act="page" data-value="diag">' + ic('diag', 18) + '<span>打开归属诊断</span></button>'
    + '</div></section>';
}
/* 归属筛选分段（iOS 顶部分段，选中态跟随 state.mOwner） */
function ownerSeg(value, label){
  return '<button class="' + (state.mOwner === value ? 'on' : '') + '" data-act="m-owner" data-value="' + value + '">' + esc(label) + '</button>';
}
function renderMobileSheet(){
  const n = state.selectedApps.length;
  return '<div class="m-sheet-mask" data-act="close-apps"></div>'
    + '<section class="m-sheet" role="dialog" aria-modal="true" aria-label="选择应用">'
    + '<div class="grabber"></div>'
    + '<div class="ms-head"><h3>选择应用</h3><button class="m-iconbtn" data-act="close-apps" aria-label="关闭">' + ic('x', 19) + '</button></div>'
    + '<div class="ms-search">' + pickerSearchField('搜索应用、PID 或包名') + '</div>'
    + '<div class="ms-list" data-scroll="sheet">' + renderPickerGroups() + '</div>'
    + '<div class="ms-foot"><button class="btn primary" data-act="apply-apps" ' + (n ? '' : 'disabled') + '>开始定向抓包（' + n + ' 个应用）</button></div>'
    + '</section>';
}
function renderDiagMobile(){
  const p = state.platform;
  const top = p === 'ios'
    ? '<div class="ios-bigtitle"><h1>诊断</h1></div>'
    : '<header class="m-topbar"><div class="m-title">归属诊断</div><div class="m-actions">'
      + '<button class="m-iconbtn" data-act="export-diag" aria-label="导出诊断快照">' + ic('share', 19) + '</button>'
      + '</div></header>';
  const comps = META[p].diag;
  return top
    + '<div class="m-scroll" data-scroll="m">'
    + '<div class="m-diag">'
    + '<div class="m-metrics">' + metricCards(4, true) + '</div>'
    + '<section class="m-panel"><h4>归属分布（最近 10,000 包）</h4>' + distBar() + '</section>'
    + '<section class="m-panel"><h4>归属组件 · ' + esc(META[p].name) + '</h4><div class="comp-list">' + comps.map(compRow).join('') + '</div></section>'
    + '<section class="m-panel"><h4>异常明细：迟到包与未归属</h4>' + diagDetailList() + '</section>'
    + '</div></div>';
}
function renderMobileDrawer(){
  const pkt = PACKETS.find(x => x.seq === state.detailId);
  if (!pkt) return '';
  return '<div class="m-drawer-wrap">'
    + '<div class="m-drawer-mask" data-act="close-detail"></div>'
    + '<section class="m-drawer" role="dialog" aria-modal="true" aria-label="包详情">'
    + '<div class="grabber"></div>'
    + '<div class="dr-head"><h3>包 #' + pkt.seq + '</h3><button class="m-iconbtn" data-act="open-menu" data-id="' + pkt.seq + '" data-trigger="OverflowButton" aria-label="更多操作">' + ic('more', 19) + '</button><button class="m-iconbtn" data-act="close-detail" aria-label="关闭">' + ic('x', 19) + '</button></div>'
    + '<div class="dr-body" data-scroll="drawer">'
    + detailTags(pkt) + detailKv(pkt) + detailNote(pkt) + tcpSeqTable(pkt) + detailActions(pkt)
    + '</div></section></div>';
}
function renderTabbar(){
  const p = state.platform;
  const items = [['workspace','抓包','pulse'],['apps','应用','apps'],['wechat','微信','cube'],['tools','工具','gear'],['diag','诊断','diag']];
  let html = '';
  items.forEach(([k, label, icon]) => {
    const on = state.page === k;
    if (p === 'android'){
      html += '<button class="mt-item ' + (on ? 'on' : '') + '" data-act="page" data-value="' + k + '"><span class="mt-ind">' + ic(icon, 20) + '</span><span>' + label + '</span></button>';
    } else {
      html += '<button class="mt-item ' + (on ? 'on' : '') + '" data-act="page" data-value="' + k + '">' + ic(icon, 22) + '<span>' + label + '</span></button>';
    }
  });
  const extras = p === 'ios' ? [['会话','clock','sessions'],['设置','gear','config']] : (p === 'harmonyos' ? [['会话','clock','sessions'],['设置','gear','config']] : []);
  extras.forEach(([label, icon, dlg]) => {
    html += '<button class="mt-item" data-act="open-dialog" data-dialog="' + dlg + '">' + ic(icon, 22) + '<span>' + label + '</span></button>';
  });
  return '<nav class="m-tabbar">' + html + '</nav>';
}
/* v3.0 移动端「工具」页：只列 MobileAvailable 的面板（W5），不可用面板不出现 */
function renderToolsMobile(){
  const p = state.platform;
  const top = p === 'ios'
    ? '<div class="ios-bigtitle"><h1>工具</h1></div>'
    : '<header class="m-topbar"><div class="m-title">工具</div><div class="m-actions">'
      + '<button class="m-iconbtn" data-act="open-dialog" data-dialog="capture" aria-label="捕获配置">' + ic('gear', 19) + '</button>'
      + '</div></header>';
  /* v3.2：只列当前模式可用的移动面板（网卡面板在移动端无桌面网卡能力，不出现） */
  const rows = PANEL_DEFS.filter(d => d.mobile && panelVisible(d)).map(d =>
    '<button class="mp-row" data-act="mobile-panel" data-value="' + d.id + '">'
    + '<span class="mp-ico">' + ic(d.icon, 16) + '</span>'
    + '<span class="mp-meta"><span class="mp-name">' + esc(d.title) + '</span>'
    + '<span class="mp-sub">' + esc(GROUP_NAME[d.group] || d.group) + (d.id === 'packet' ? ' · 五页签' : d.id === 'toolbox' ? ' · 本地执行 · 按协议' : d.id === 'protocols' ? ' · 分层统计' : '') + '</span></span>'
    + ic('chevron', 15) + '</button>').join('');
  /* v3.1：移动端会话与配置入口（同一套对话框与数据，只切换页签排布） */
  const sess = curSession();
  return top
    + '<div class="m-scroll" data-scroll="m">'
    + '<section class="m-panel"><h4>会话 · ' + esc(sess.name) + '</h4>'
    + '<div style="display:flex;flex-wrap:wrap;gap:6px;padding:2px 2px 4px">'
    + '<button class="chip" data-act="open-dialog" data-dialog="sessions">' + ic('clock', 12) + '会话管理（' + SESSIONS.length + '）</button>'
    + '<button class="chip" data-act="open-dialog" data-dialog="config">' + ic('gear', 12) + '配置中心</button>'
    + '<button class="chip" data-act="mobile-panel" data-value="protocols">' + ic('menu', 12) + '协议分层</button>'
    + '</div>'
    + '<p class="m-note" style="margin:2px 2px 0">采集方式：' + MODE_LABEL[state.captureMode] + '通道（' + esc(MODE_HINT[state.captureMode]) + '）· ' + esc(channelStatusText()) + '</p>'
    + '</section>'
    + '<div class="m-tools-grid">' + rows + '</div>'
    + '<div class="m-footnote">移动端只读子集：发送器 / HTTP 发送器 / 修改器 / 回复器 / 重定向 / 转发器 / 取值器 / 拦截器 / 解码器在桌面端使用（W5）。</div></div>'
    + renderFab();
}
function renderMobilePanel(){
  const def = PANEL_BY_ID[state.mobilePanel];
  if (!def) return '';
  return '<div class="m-sheet-mask" data-act="mobile-panel-close"></div>'
    + '<section class="m-sheet full" role="dialog" aria-modal="true" aria-label="' + esc(def.title) + '">'
    + '<div class="grabber"></div>'
    + '<div class="ms-head"><h3>' + esc(def.title) + '</h3><button class="m-iconbtn" data-act="mobile-panel-close" aria-label="关闭">' + ic('x', 19) + '</button></div>'
    + '<div class="ms-body" data-scroll="mpanel">' + renderPanelBody(def.id) + '</div>'
    + '</section>';
}
function renderMobile(){
  const p = state.platform;
  const overlay = p === 'ios' ? '<div class="island"></div>' : '<div class="punch"></div>';
  const homeBar = p === 'ios' ? '<div class="home-bar"></div>' : '';
  let pageBody;
  if (state.page === 'diag') pageBody = renderDiagMobile() + renderTabbar();
  else if (state.page === 'wechat') pageBody = renderWechatMobile() + renderTabbar();
  else if (state.page === 'tools') pageBody = renderToolsMobile() + renderTabbar();
  else pageBody = renderWsMobile() + renderTabbar();
  const sheet = state.page === 'apps' ? renderMobileSheet() : '';
  const drawer = state.detailOpen && state.page === 'workspace' ? renderMobileDrawer() : '';
  return '<div class="deck deck-mobile">'
    + '<div class="phone phone-' + p + '"><div class="phone-screen">'
    + overlay + homeBar
    + '<div class="m-status"><span class="ms-time">9:41</span><span class="ms-icons">' + statusIcons() + '</span></div>'
    + '<div class="m-app"><div class="m-page">' + pageBody + '</div>' + sheet + drawer + renderMobilePanel() + renderDialogs() + '</div>'
    + renderBinaryViewerMobile()
    + renderContextMenuMobile()
    + '</div></div></div>';
}
