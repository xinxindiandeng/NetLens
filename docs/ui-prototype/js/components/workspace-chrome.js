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
function renderDock(){
  const active = PANEL_BY_ID[state.dockPanel] && panelVisible(PANEL_BY_ID[state.dockPanel]) ? state.dockPanel : 'detail';
  const def = PANEL_BY_ID[active];
  const list = channelPanels();                   /* v3.6：脚标只数当前通道的面板 */
  const total = list.length;
  const idx = list.findIndex(p => p.id === active) + 1;
  return '<aside class="dock">'
    + '<div class="dock-head">' + ic(def.icon, 13) + '<b>' + esc(def.title) + '</b>'
    + '<span class="tag">' + esc(GROUP_NAME[def.group] || def.group) + '</span></div>'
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

/* 主工具栏（v3.5）：只留采集控制 + 工具菜单 + 配置/断点 + 计数；
 * 通道切换交给左侧导航（一页一条通道），目标（接口/应用/代理）在目标条。 */
function renderToolbar(){
  const on = state.capturing;
  const ro = readonlySession();          /* v3.3：历史会话只读，启停/清空/重启一律禁用 */
  const bp = state.breakpoint || 'off';
  const bpLabel = bp === 'off' ? 'HTTP断点：关' : bp === 'all' ? '断点：全部' : '断点：HTTP';
  const roTip = ro ? '（历史会话只读：请新建会话）' : '';
  return '<div class="toolbar">'
    + '<button class="tool primary" data-act="capture-start" title="启动本通道采集 F5' + roTip + '" ' + (on || ro ? 'disabled' : '') + '>' + ic('play', 12) + '启动</button>'
    + '<button class="tool" data-act="capture-stop" title="停止本通道采集 F6' + roTip + '" ' + (on && !ro ? '' : 'disabled') + '>' + ic('stop', 12) + '停止</button>'
    + '<button class="tool" data-act="capture-restart" title="重新开始：仅清空本通道当前会话' + roTip + '" ' + (ro ? 'disabled' : '') + '>' + ic('pulse', 12) + '重新开始</button>'
    + '<button class="tool" data-act="capture-clear" title="清空本通道当前会话的包' + roTip + '" ' + (ro ? 'disabled' : '') + '>' + ic('x', 12) + '清空</button>'
    + '<span class="tool-sep"></span>'
    + '<button class="tool" data-act="open-dialog" data-dialog="config">' + ic('gear', 12) + '配置 F4</button>'
    + '<button class="tool ' + (bp === 'off' ? '' : 'on') + '" data-act="breakpoint">' + ic('sliders', 12) + bpLabel + '</button>'
    + '<span class="tool-right">已捕获 <b class="num">' + PACKETS.length + '</b> · 已显示 <b class="num">' + workPkts().length + '</b></span>'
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
function renderFilterbar(){
  const f = state.filter;
  const count = (fn) => PACKETS.filter(fn).length;
  const chip = (key, value, label, n) => '<button class="fchip ' + (f[key] === value ? 'on' : '') + '" data-act="filter" data-key="' + key + '" data-value="' + value + '">' + label + (n != null ? '<span class="n">' + n + '</span>' : '') + '</button>';
  /* v3.7：网卡通道是帧与流，没有「方法」概念——筛选栏只留方向 / 协议 / 状态（分类交给视图子标签） */
  const nicMode = state.captureMode === 'nic';
  return '<div class="filterbar">'
    + '<span class="fcap">方向</span>'
    + chip('dir','all','全部', PACKETS.length) + chip('dir','out','发送', count(p => p.dir === 'out')) + chip('dir','in','接收', count(p => p.dir === 'in'))
    + '<span class="fsep"></span><span class="fcap">协议</span>'
    + chip('proto','all','全部') + chip('proto','TCP','TCP', count(p => /TCP|TLS|SSH/.test(p.stack))) + chip('proto','UDP','UDP', count(p => /UDP/.test(p.stack))) + chip('proto','HTTP','HTTP', count(p => p.method !== '—'))
    + (nicMode ? '' : '<span class="fsep"></span><span class="fcap">方法</span>'
      + chip('method','all','全部') + chip('method','GET','GET', count(p => p.method === 'GET')) + chip('method','POST','POST', count(p => p.method === 'POST')))
    + '<span class="fsep"></span><span class="fcap">状态</span>'
    + chip('status','all','全部') + chip('status','pass','放行', count(p => p.status === 'pass')) + chip('status','blocked','已拦截', count(p => p.status === 'blocked'))
    + chip('status','modified','已修改', count(p => p.status === 'modified')) + chip('status','sent','已发送', count(p => p.status === 'sent'))
    + '<span class="fsep"></span><button class="fchip" data-act="filter-clear">清空筛选</button>'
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
