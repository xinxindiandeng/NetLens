/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.23）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 工作台骨架：面板体、功能坞、主工具栏、会话条、筛选栏、采集控制
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function renderPanelBody(id){
  const def = PANEL_BY_ID[id];
  if (!def) return '<p class="dp-hint">面板不存在（WKS-2002）。</p>';
  if (!META[state.platform].desktop && !def.mobile){
    return '<h4 class="dp-title">' + esc(def.title) + '</h4><div class="note-strip">该面板在移动端不可用（无本机发送/代理通道）：显示原因而不是空白，桌面端可完整使用（W5）。</div>';
  }
  const fn = PANEL_BODY[def.body || def.id];
  if (fn) return fn() + relatedPanels(id);
  if (PANEL_SPECS[id]) return specPanel(def) + relatedPanels(id);       /* v3.6：声明式面板 */
  return '<p class="dp-hint">面板未实现（WKS-2002）。</p>';
}
/* v3.26：面板底部「相关面板」快捷跳转（同通道或三通道共用；桌面按承载面走 panel 分流，移动端只列 mobile 面板） */
function relatedPanels(id){
  const ids = (typeof PANEL_RELATED !== 'undefined' && PANEL_RELATED[id]) || [];
  const desk = META[state.platform].desktop;
  const list = ids.filter(x => x !== id && PANEL_BY_ID[x] && panelVisible(PANEL_BY_ID[x]) && (desk || PANEL_BY_ID[x].mobile));
  if (!list.length) return '';
  const act = desk ? 'panel' : 'mobile-panel';
  return '<div class="dp-related"><span class="dp-related-cap">相关面板</span>'
    + list.map(x => { const d = PANEL_BY_ID[x];
      return '<button class="dp-rel" data-act="' + act + '" data-value="' + x + '" title="' + esc(GROUP_NAME[d.group] || d.group) + (desk && d.surface === 'dialog' ? ' · 弹窗' : '') + '">' + ic(d.icon, 11) + esc(d.title) + '</button>'; }).join('')
    + '</div>';
}
function renderDock(drawer){
  /* v3.23：右侧功能坞只承载轻量面板（surface = dock）；当前指向复杂面板时不渲染在坞里，回落到详情 */
  const cur = PANEL_BY_ID[state.dockPanel];
  const active = cur && panelVisible(cur) && cur.surface !== 'dialog' ? state.dockPanel : 'detail';
  const def = PANEL_BY_ID[active];
  const list = dockPanels();                      /* v3.6：脚标只数当前通道的面板；v3.23：只列轻量面板 */
  const total = list.length;
  const idx = list.findIndex(p => p.id === active) + 1;
  /* v3.12：功能坞顶部加一排带图标的页签（对齐 Fatbeans 右侧页签行），窄时横向滑动；网卡页作为可收起抽屉出现 */
  const tabs = '<div class="dock-tabs" data-scroll="docktabs" role="tablist" aria-label="工具面板（轻量）">'
    + list.map(d => '<button class="dt ' + (d.id === active ? 'on' : '') + '" role="tab" aria-selected="' + (d.id === active) + '" data-act="panel" data-value="' + d.id + '" title="' + esc(d.title) + ' · ' + esc(GROUP_NAME[d.group] || d.group) + '">' + ic(d.icon, 13) + '</button>').join('')
    + '</div>';
  return '<aside class="dock' + (drawer ? ' dock-drawer' : '') + '">'
    + tabs
    + '<div class="dock-head">' + ic(def.icon, 13) + '<b>' + esc(def.title) + '</b>'
    + '<span class="tag">' + esc(GROUP_NAME[def.group] || def.group) + '</span>'
    /* v3.26：轻量面板也可放大到弹窗（同一 renderPanelBody，更宽；关闭后回到功能坞原面板） */
    + '<button class="icon-btn" data-act="panel-expand" title="放大到弹窗（同一内容、更宽，适合长清单与表格；关闭后回到功能坞）" aria-label="放大到弹窗">' + ic('expand', 12) + '</button>'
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
  /* v3.23：当前激活面板（功能坞或弹窗）；复杂面板（surface = dialog）在菜单项右侧标「弹窗」，点了以模态弹窗打开 */
  const cur = PANEL_BY_ID[state.panelDialog || state.dockPanel];
  return '<span class="tool-menus">' + PANEL_GROUPS.map(([g, label]) => {
    const arr = PANEL_DEFS.filter(d => d.group === g && panelVisible(d));
    if (!arr.length) return '';
    const open = state.menuGroup === g;
    return '<span class="pmenu">'
      + '<button class="tool ' + (open || (cur && cur.group === g) ? 'on' : '') + '" data-act="pmenu" data-value="' + g + '" aria-expanded="' + open + '">'
      + label + ic('chevron', 10) + '</button>'
      + (open ? '<div class="pmenu-pop" role="menu">'
          + arr.map(d => '<button class="pmenu-item ' + (state.dockPanel === d.id || state.panelDialog === d.id ? 'on' : '') + '" role="menuitem" data-act="panel" data-value="' + d.id + '"'
            + (d.surface === 'dialog' ? ' title="内容较多：以弹窗打开，便于查看与修改"' : '') + '>'
            + ic(d.icon, 12) + '<span>' + esc(d.title) + '</span>'
            + (d.surface === 'dialog' ? '<i class="pm-tag">弹窗</i>' : '') + '</button>').join('')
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
  const startBtn = '<button class="tool ' + (on ? '' : 'primary') + '" data-act="capture-start" title="启动本通道采集（F5 为当前页刷新）' + roTip + '" ' + (on || ro ? 'disabled' : '') + '>' + ic('play', 12) + (mode === 'nic' ? '开始抓包' : '启动') + '</button>';
  const stopBtn = '<button class="tool ' + (on && !ro ? 'primary' : '') + '" data-act="capture-stop" title="停止本通道采集 F6' + roTip + '" ' + (on && !ro ? '' : 'disabled') + '>' + ic('stop', 12) + (mode === 'nic' ? '停止抓包' : '停止') + '</button>';
  const bpBtn = '<button class="tool ' + (bp === 'off' ? '' : 'on') + '" data-act="breakpoint" title="HTTP 断点（' + bp + '）：关闭 / 仅 HTTP / 全部协议">' + ic('sliders', 12) + (bp === 'off' ? '断点' : bp === 'all' ? '断点·全部' : '断点·HTTP') + '</button>';
  const menus = '<span class="tool-right">' + renderToolMenus() + '</span>';
  if (mode === 'nic'){
    return '<div class="toolbar">'
      + startBtn + stopBtn
      + '<span class="tool-sep"></span>'
      + '<button class="tool" data-act="panel" data-value="pcapfile" title="打开 PCAP 分析（离线解析 pcap / pcapng）">' + ic('menu', 12) + '分析文件</button>'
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

/* ============ v3.14：命令面板（Ctrl/⌘+K）——参考 Linear / Raycast 的键盘优先入口 ============
 * 一个浮层统一入口：跳转页面 / 打开右侧面板 / 执行当前通道常用动作；↑↓ 选择、Enter 执行、Esc 关闭。 */
function cmdkCommands(){
  const pages = [
    ['workspace', '抓包工作台', '网卡通道 · easytshark 布局', 'pulse'],
    ['apps', '应用抓包', '应用通道 · 进程定向抓包', 'apps'],
    ['web', 'Web 抓包', 'Web 通道 · 本地代理 + HTTPS 解密', 'share'],
    ['diag', '归属诊断', '归属质量分布与组件状态', 'diag'],
    ['wechat', '微信与小程序', '§32 专项工作台', 'cube']
  ].map(([p, label, hint, icon]) => ({ group:'跳转页面', id:'page:' + p, label, hint, icon, kw:'page ' + p }));
  const panels = PANEL_DEFS.filter(d => panelVisible(d)).map(d => ({
    group:'打开面板', id:'panel:' + d.id, label:d.title, hint:(GROUP_NAME[d.group] || d.group) + ' · 右侧功能坞', icon:d.icon, kw:'panel ' + d.id + ' ' + d.group
  }));
  const acts = [
    { id:'act:capture-start', label:'开始 / 继续抓包', hint:'启动当前通道采集', icon:'play', kw:'start capture f5' },
    { id:'act:capture-stop', label:'停止抓包', hint:'停止当前通道采集 F6', icon:'stop', kw:'stop capture f6' },
    { id:'act:capture-pause', label:'挂机（暂停采集）', hint:'会话与已捕获包保持', icon:'pulse', kw:'pause' },
    { id:'act:capture-restart', label:'重新开始', hint:'清空本通道当前会话并重新采集 F7', icon:'refresh', kw:'restart f7' },
    { id:'act:capture-clear', label:'清空当前会话', hint:'清空本通道当前会话的包', icon:'x', kw:'clear' },
    { id:'dialog:nic', label:'捕获过滤…', hint:'网卡与 BPF 捕获过滤器', icon:'sliders', kw:'nic bpf filter' },
    { id:'dialog:procs', label:'获取系统进程', hint:'选择应用抓包目标进程', icon:'apps', kw:'process app' },
    { id:'dialog:proxy', label:'代理设置', hint:'Web 通道代理监听与上游', icon:'gear', kw:'proxy web' },
    { id:'dialog:sessions', label:'会话管理', hint:'切换 / 新建 / 导出会话', icon:'clock', kw:'session' },
    { id:'dialog:config', label:'配置中心', hint:'捕获 / 代理 / 外观 / 快捷键 F4', icon:'gear', kw:'config f4' },
    { id:'act:sess-new', label:'新建会话', hint:'在当前通道新建会话并开始采集', icon:'plus', kw:'new session' },
    { id:'act:sess-save', label:'保存当前会话', hint:'落盘（append-only + Checkpoint）', icon:'check', kw:'save session' },
    { id:'act:sess-export', label:'导出当前会话', hint:'按存储配置导出当前通道会话', icon:'share', kw:'export session' },
    { id:'act:toggle-picker', label:'显示 / 隐藏左侧列表', hint:'把宽度让给抓包区（网卡 / 应用页）', icon:'panel', kw:'picker list' },
    { id:'act:txn-batch', label:'切换批量解码', hint:'应用 / Web 通道：封包列表 ↔ 批量解码', icon:'cube', kw:'batch decode' },
    { id:'act:bin', label:'打开字节查看器', hint:'当前包的 Hex / 文本双栏视图 Ctrl+Shift+B', icon:'search', kw:'hex bin viewer' },
    { id:'act:theme', label:'切换主题（亮色 / 暗色 / 跟随系统）', hint:'三态循环切换', icon:'sun', kw:'theme dark light system' },
    { id:'act:dock-open', label:'展开右侧功能坞', hint:'显示当前面板', icon:'panel', kw:'dock open' },
    { id:'act:dock-close', label:'收起右侧功能坞', hint:'隐藏当前面板', icon:'x', kw:'dock close' }
  ].map(c => Object.assign({ group:'常用动作' }, c));
  return pages.concat(panels, acts);
}
function cmdkFiltered(){
  const q = state.cmdQuery.trim().toLowerCase();
  const all = cmdkCommands();
  if (q){
    /* v3.15：相关度排序——标题前缀命中 > 标题包含 > 关键字命中，同分保持原顺序 */
    const score = c => {
      const l = c.label.toLowerCase();
      if (l.indexOf(q) === 0) return 0;
      if (l.indexOf(q) > 0) return 1;
      if ((c.kw || '').toLowerCase().indexOf(q) >= 0) return 2;
      return 3;
    };
    return all.filter(c => (c.label + ' ' + c.hint + ' ' + c.kw).toLowerCase().indexOf(q) >= 0)
      .map((c, i) => ({ c, i, s: score(c) }))
      .sort((a, b) => a.s - b.s || a.i - b.i)
      .map(x => x.c);
  }
  /* v3.15：空查询时把最近使用的命令置顶为「最近使用」分组（最多 5 条，其余保持原分组顺序） */
  const recent = (state.cmdRecent || []).map(id => all.find(c => c.id === id)).filter(Boolean)
    .map(c => Object.assign({}, c, { group:'最近使用' }));
  const seen = recent.map(c => c.id);
  return recent.concat(all.filter(c => seen.indexOf(c.id) < 0));
}
function renderCmdk(){
  if (!state.cmdOpen) return '';
  const list = cmdkFiltered();
  const idx = list.length ? Math.min(Math.max(0, state.cmdIndex), list.length - 1) : 0;
  let html = '', lastGroup = '';
  list.forEach((c, i) => {
    if (c.group !== lastGroup){ lastGroup = c.group; html += '<div class="cmdk-cap">' + esc(c.group) + '</div>'; }
    html += '<button class="cmdk-item ' + (i === idx ? 'on' : '') + '" data-act="cmdk-run" data-value="' + esc(c.id) + '" data-idx="' + i + '" role="option" aria-selected="' + (i === idx) + '">'
      + ic(c.icon, 14) + '<span class="cmdk-label">' + esc(c.label) + '</span><span class="cmdk-hint">' + esc(c.hint) + '</span></button>';
  });
  if (!list.length) html = '<div class="cmdk-empty">' + ic('search', 22) + '<span>没有匹配「' + esc(state.cmdQuery.trim()) + '」的命令</span></div>';
  return '<div class="cmdk-mask" data-act="cmdk-close"></div>'
    + '<div class="cmdk" role="dialog" aria-modal="true" aria-label="命令面板">'
    + '<div class="cmdk-head">' + ic('search', 15)
    + '<input data-role="cmdk-q" data-focus="cmdk-q" type="text" placeholder="搜索页面、面板或动作…（例如：进程 / 过滤 / 主题）" value="' + esc(state.cmdQuery) + '" autocomplete="off" spellcheck="false" aria-label="搜索命令">'
    + '<kbd>Esc</kbd></div>'
    + '<div class="cmdk-list" data-scroll="cmdk" role="listbox">' + html + '</div>'
    + '<div class="cmdk-foot"><span><kbd>↑</kbd><kbd>↓</kbd> 选择</span><span><kbd>Enter</kbd> 执行</span><span><kbd>Ctrl</kbd>+<kbd>K</kbd> 开关</span><span class="cmdk-count">' + list.length + ' 项</span></div>'
    + '</div>';
}
