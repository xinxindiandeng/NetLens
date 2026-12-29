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

/* 主工具栏（v3.13 简洁化）：只保留当前通道最常用的采集动作 + 右侧面板菜单。
 *  - 网卡（easytshark）：开始抓包 / 停止抓包（采集中蓝底主按钮）/ 分析文件 / 保存 / 捕获过滤… / HTTP 断点；
 *  - 应用（FatbeansCreater）：获取进程 / 启动 / 停止 / 挂机 / 重开 / 清空 / 断点；
 *  - Web（Reqable + Fatbeans）：代理设置 / 启动 / 停止 / 挂机 / 重开 / 清空 / 断点；
 *  - 面板菜单（六分组二级菜单）固定在右侧，点选面板即展开右侧功能坞；会话/配置入口在顶栏图标。 */
function renderToolbar(){
  const on = state.capturing;
  const ro = readonlySession();          /* v3.3：历史会话只读，启停/清空/重启一律禁用 */
  const bp = state.breakpoint || 'off';
  const roTip = ro ? '（历史会话只读：请新建会话）' : '';
  const mode = state.captureMode;
  const startBtn = '<button class="tool ' + (on ? '' : 'primary') + '" data-act="capture-start" title="启动本通道采集 F5' + roTip + '" ' + (on || ro ? 'disabled' : '') + '>' + ic('play', 12) + (mode === 'nic' ? '开始抓包' : '启动') + '</button>';
  const stopBtn = '<button class="tool ' + (on && !ro ? 'primary' : '') + '" data-act="capture-stop" title="停止本通道采集 F6' + roTip + '" ' + (on && !ro ? '' : 'disabled') + '>' + ic('stop', 12) + (mode === 'nic' ? '停止抓包' : '停止') + '</button>';
  const bpBtn = '<button class="tool ' + (bp === 'off' ? '' : 'on') + '" data-act="breakpoint" title="HTTP 断点（' + bp + '）：关闭 / 仅 HTTP / 全部协议">' + ic('sliders', 12) + (bp === 'off' ? '断点' : bp === 'all' ? '断点·全部' : '断点·HTTP') + '</button>';
  const menus = '<span class="tool-right">' + renderToolMenus() + '</span>';
  if (mode === 'nic'){
    return '<div class="toolbar">'
      + startBtn + stopBtn
      + '<span class="tool-sep"></span>'
      + '<button class="tool" data-act="toast" data-msg="原型示意：分析文件（打开 pcap / pcapng 会话，离线解析）">' + ic('menu', 12) + '分析文件</button>'
      + '<button class="tool" data-act="sess-save" title="保存当前会话">' + ic('check', 12) + '保存</button>'
      + '<span class="tool-sep"></span>'
      + '<button class="tool" data-act="open-dialog" data-dialog="nic" title="网卡与捕获过滤器（BPF）">' + ic('sliders', 12) + '捕获过滤…</button>'
      + bpBtn
      + menus + '</div>';
  }
  const targetBtn = mode === 'app'
    ? '<button class="tool" data-act="open-dialog" data-dialog="procs" title="获取系统进程：选择一个或多个程序，也可以全选">' + ic('apps', 12) + '获取进程</button>'
    : '<button class="tool" data-act="open-dialog" data-dialog="proxy" title="代理监听与上游设置">' + ic('share', 12) + '代理 ' + esc(WEB_CFG.listen) + '</button>';
  return '<div class="toolbar">'
    + targetBtn
    + '<span class="tool-sep"></span>'
    + startBtn + stopBtn
    + '<button class="tool" data-act="capture-pause" title="挂机：暂停采集，会话与已捕获包保持" ' + (on && !ro ? '' : 'disabled') + '>' + ic('pulse', 12) + '挂机</button>'
    + '<button class="tool" data-act="capture-restart" title="重新开始：仅清空本通道当前会话（F7）" ' + (ro ? 'disabled' : '') + '>' + ic('pulse', 12) + '重开</button>'
    + '<button class="tool" data-act="capture-clear" title="清空本通道当前会话的包' + roTip + '" ' + (ro ? 'disabled' : '') + '>' + ic('x', 12) + '清空</button>'
    + bpBtn
    + menus + '</div>';
}
