/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 平台/页面切换、应用选择与生效
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function setPlatform(v){
  if (!TOKENS[v]) return;
  const wasDesktop = META[state.platform].desktop;
  state.platform = v;
  const isDesktop = META[v].desktop;
  /* 工具页是移动端专属：切到桌面端回落到工作台，避免内容与导航不一致 */
  if (isDesktop && state.page === 'tools') state.page = 'workspace';
  if (!isDesktop && state.page === 'web') state.page = 'workspace';   /* v3.5：移动端无 Web 代理页 */
  if (!isDesktop){ state.mobilePanel = null; state.panelDialog = null; }   /* v3.23：移动端没有右侧功能坞与面板弹窗，统一走全屏 Sheet */
  if (isDesktop !== wasDesktop){
    state.detailOpen = isDesktop && !!PAGE_CHANNEL[state.page];
    state.detailId = isDesktop && PACKETS.length ? PACKETS[0].seq : null;
    /* 跨形态切换：关闭菜单与查看器，重置行宽与选区，避免旧形态叠加层残留 */
    state.menu = { open:false, pktId:null, kind:'packet', x:0, y:0, trigger:'SecondaryClick', items:[], hl:-1 };
    state.binv = { open:false, pktId:null, source:'raw', bytesPerRow: isDesktop ? 16 : 8, upper:false, spaced:true, offsetBase:16,
      encoding:'auto', showRegions:true, selStart:null, selEnd:null, anchor:null,
      find:{ open:false, query:'', mode:'auto', hits:[], idx:-1, error:'', pattern:'' }, notes:[], noteDraft:null };
  }
  if (isDesktop && PAGE_CHANNEL[state.page] && state.detailId == null){
    state.detailId = PACKETS.length ? PACKETS[0].seq : null;
    state.detailOpen = PACKETS.length > 0;
  }
  if (!isDesktop) state.detailOpen = false;
  render();
}

function setPage(v){
  if (!['workspace','apps','web','diag','wechat','tools'].includes(v)) return;
  state.page = v;
  state.appQuery = '';
  state.mobilePanel = null;
  state.panelDialog = null;                /* v3.23：切页关闭复杂面板弹窗 */
  state.menuGroup = null;
  state.appPicker = false;
  /* v3.5：一页一条通道——进页面即换到该页通道（各通道自己的采集开关与会话都保留） */
  if (PAGE_CHANNEL[v]){
    if (state.page !== v){
      /* v3.13：切换页面时重置应用 / Web 过滤表达式、分页与批量解码，避免跨通道串筛选 */
      state.txnQuery = ''; state.txnPage = 1; state.listTab = 'packets';
    }
    loadChannel(PAGE_CHANNEL[v]);
    const cur = PANEL_BY_ID[state.dockPanel];
    /* 该通道不可用的面板、或承载面是弹窗的面板，自动回落到详情（轻量面板常驻右侧功能坞） */
    if (!cur || !panelVisible(cur) || cur.surface === 'dialog') state.dockPanel = 'detail';
  }
  if (META[state.platform].desktop){
    if (PAGE_CHANNEL[v]){
      if (state.detailId == null && PACKETS.length) state.detailId = PACKETS[0].seq;
      state.detailOpen = PACKETS.length > 0;
    }
  } else {
    state.detailOpen = false;
  }
  render();
}

function toggleApp(id){
  if (!APP_BY_ID[id]) return;
  const i = state.selectedApps.indexOf(id);
  if (i >= 0) state.selectedApps.splice(i, 1);
  else state.selectedApps.push(id);
  render();
}
function removeApp(id){
  const i = state.selectedApps.indexOf(id);
  if (i >= 0){ state.selectedApps.splice(i, 1); }
  render();
}
function applyApps(){
  if (!state.selectedApps.length) return;
  const names = state.selectedApps.map(id => APP_BY_ID[id] ? APP_BY_ID[id].name : id);
  state.page = 'apps';                    /* v3.5：选择器并入应用抓包页，生效后留在本页看包 */
  state.appPicker = false;
  state.dialog = null;                    /* v3.13：系统进程对话框应用后关闭 */
  state.appQuery = '';
  if (state.captureMode !== 'app') loadChannel('app');
  state.detailOpen = META[state.platform].desktop;
  render();
  toast('已应用到应用通道抓包范围：' + names.join('、') + '（' + names.length + ' 个）');
}
