/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.23）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 对话框：二级代理行、配置中心分节、会话管理、捕获/代理/关于
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
const UPSTREAM = [
  { id:1, addr:'127.0.0.1:1080', type:'SOCKS5', on:true },
  { id:2, addr:'10.0.2.9:8080', type:'HTTP', on:false }
];
function dlgRow(label, inner){ return '<div class="dp-row"><label>' + esc(label) + '</label><div class="grow">' + inner + '</div></div>'; }
/* v3.1：配置中心各页签内容（字段全部走 data-field → FIELD_ROOTS，保存/恢复默认见 §27.3） */
function cfgPane(tab){
  if (tab === 'capture'){
    return '<h5 class="dp-hint" style="margin:0">协议解析（关闭仅影响解析，不影响抓帧）</h5>'
      + '<div style="display:flex;flex-wrap:wrap;gap:10px">'
      + ['tcp','udp','http','https','ws'].map(k => '<label class="chk"><input type="checkbox" data-field="cap.' + k + '" ' + (CAP_CFG[k] ? 'checked' : '') + '>' + k.toUpperCase() + '</label>').join('')
      + '</div>'
      + '<h5 class="dp-hint" style="margin:4px 0 0">抓包范围</h5>'
      + '<label class="chk"><input type="radio" name="cfgScope" data-field="cap.scope" value="all" ' + (CAP_CFG.scope === 'all' ? 'checked' : '') + '>全部流量</label>'
      + '<label class="chk"><input type="radio" name="cfgScope" data-field="cap.scope" value="targets" ' + (CAP_CFG.scope === 'targets' ? 'checked' : '') + '>仅目标应用（' + state.selectedApps.length + ' 个）</label>'
      + '<label class="chk"><input type="checkbox" data-field="cap.forceTcp" ' + (CAP_CFG.forceTcp ? 'checked' : '') + '>强制 TCP（跳过 TLS 解密，不影响抓帧）</label>'
      + dlgRow('默认抓包模式', '<select class="inp" data-field="cap.defaultMode">'
        + CAPTURE_MODES.map(([k, l]) => '<option value="' + k + '" ' + (CAP_CFG.defaultMode === k ? 'selected' : '') + '>' + l + '抓包</option>').join('')
        + '</select>')
      + '<label class="chk"><input type="checkbox" data-field="nic.promisc" ' + (NIC_CFG.promisc ? 'checked' : '') + '>网卡模式默认开启混杂模式（应用模式无效）</label>'
      + dlgRow('捕获数量', '<select class="inp" data-field="captureLimit">'
        + [0,500,1000,10000].map(n => '<option value="' + n + '" ' + ((state.captureLimit || 0) === n ? 'selected' : '') + '>' + (n ? n + ' 条' : '无限制') + '</option>').join('')
        + '</select>')
      + '<p class="cfg-note">协议勾选是解析开关；范围单选编译为 CaptureScope；保存后对新会话生效（CFG-2001）。</p>';
  }
  if (tab === 'proxy'){
    return dlgRow('SOCKS5', '<input class="inp" data-field="proxy.socks5" value="' + esc(PROXY_CFG.socks5) + '">')
      + dlgRow('HTTP', '<input class="inp" data-field="proxy.http" value="' + esc(PROXY_CFG.http) + '">')
      + '<label class="chk"><input type="checkbox" data-field="proxy.upstream" ' + (PROXY_CFG.upstream ? 'checked' : '') + '>启用二级代理（上游链）</label>'
      + dlgRow('上游地址', '<input class="inp" data-field="proxy.upstreamAddr" value="' + esc(PROXY_CFG.upstreamAddr) + '">')
      + dlgRow('跳过列表', '<input class="inp" data-field="proxy.bypass" value="' + esc(PROXY_CFG.bypass) + '">')
      + '<div class="dp-actions"><button class="btn" data-act="open-dialog" data-dialog="upstream">二级代理列表…</button></div>'
      + '<p class="cfg-note">端口冲突会给出可操作错误（换端口/停止占用进程）；证书入口在「隐私与安全」。</p>';
  }
  if (tab === 'service'){
    const names = { proxy:'代理服务器', api:'本地 API', webhook:'WebHook', mcp:'AI-MCP', forwarder:'转发器' };
    return sec('服务开关', ['proxy','api','webhook','mcp','forwarder'].map(k =>
        '<label class="chk"><input type="checkbox" data-field="services.' + k + '" ' + (state.services[k] ? 'checked' : '') + '>' + names[k] + '</label>').join(''))
      + sec('端口与地址',
        dlgRow('API 端口', '<input class="inp" data-field="api.port" value="' + API_CFG.port + '">')
        + dlgRow('MCP 端口', '<input class="inp" data-field="mcp.port" value="' + MCP_CFG.port + '">')
        + dlgRow('WebHook', '<input class="inp" data-field="webhook.url" value="' + esc(WEBHOOK_CFG.url) + '">'))
      + '<p class="cfg-note">服务开关与状态栏双向同步；API 默认仅回环且需 token；关闭等待在途请求排空（≤2s）。</p>';
  }
  if (tab === 'storage'){
    return dlgRow('会话目录', '<input class="inp" data-field="storage.dir" value="' + esc(STORAGE_CFG.dir) + '">')
      + dlgRow('单会话上限', '<input class="inp" type="number" min="64" data-field="storage.maxSize" value="' + STORAGE_CFG.maxSize + '">')
      + dlgRow('默认导出', '<select class="inp" data-field="storage.fmt">'
        + ['pcapng','pcap','har','json'].map(f => '<option value="' + f + '" ' + (STORAGE_CFG.fmt === f ? 'selected' : '') + '>' + f.toUpperCase() + '</option>').join('')
        + '</select>')
      + '<label class="chk"><input type="checkbox" data-field="storage.autoSave" ' + (STORAGE_CFG.autoSave ? 'checked' : '') + '>自动保存（增量写入，崩溃可恢复）</label>'
      + '<label class="chk"><input type="checkbox" data-field="storage.includePayload" ' + (STORAGE_CFG.includePayload ? 'checked' : '') + '>导出包含载荷（关闭仅导出头与元数据）</label>'
      + '<p class="cfg-note">上限单位为 MB，达到后滚动淘汰最旧包（STO-2004）；目录不可写时明确报错并保留原设置。</p>';
  }
  if (tab === 'privacy'){
    return '<label class="chk"><input type="checkbox" data-field="privacy.redactTokens" ' + (PRIVACY_CFG.redactTokens ? 'checked' : '') + '>导出/日志自动脱敏 token 与 Cookie</label>'
      + '<label class="chk"><input type="checkbox" data-field="privacy.maskHeaders" ' + (PRIVACY_CFG.maskHeaders ? 'checked' : '') + '>界面默认遮蔽敏感头（Authorization / Cookie）</label>'
      + '<label class="chk"><input type="checkbox" data-field="privacy.revealWatermark" ' + (PRIVACY_CFG.revealWatermark ? 'checked' : '') + '>解密明文显示带水印（B5 强制）</label>'
      + '<label class="chk"><input type="checkbox" data-field="privacy.crashReport" ' + (PRIVACY_CFG.crashReport ? 'checked' : '') + '>崩溃报告（不含载荷与凭据）</label>'
      + dlgRow('遥测', '<select class="inp" data-field="privacy.telemetry">'
        + [['off','关闭（默认）'],['basic','仅匿名启动计数']].map(([v,l]) => '<option value="' + v + '" ' + (PRIVACY_CFG.telemetry === v ? 'selected' : '') + '>' + l + '</option>').join('')
        + '</select>')
      + '<div class="dp-actions"><button class="btn" data-act="goto-panel" data-value="nicca">证书管理…</button></div>'
      + '<p class="cfg-note">关闭脱敏只影响显示与导出，不改变抓包；诊断包永不包含 token 与解密密钥。</p>';
  }
  if (tab === 'appear'){
    return dlgRow('主题', '<select class="inp" data-field="appear.theme">'
        + ['跟随系统','亮色','暗色'].map(v => '<option ' + (APPEAR_CFG.theme === v ? 'selected' : '') + '>' + v + '</option>').join('') + '</select>')
      + dlgRow('密度', '<select class="inp" data-field="appear.density">'
        + ['紧凑','标准','宽松'].map(v => '<option ' + (APPEAR_CFG.density === v ? 'selected' : '') + '>' + v + '</option>').join('') + '</select>')
      + '<label class="chk"><input type="checkbox" data-field="appear.zebra" ' + (APPEAR_CFG.zebra ? 'checked' : '') + '>包列表斑马纹</label>'
      + '<label class="chk"><input type="checkbox" data-field="appear.animations" ' + (APPEAR_CFG.animations ? 'checked' : '') + '>面板切换动效</label>'
      + '<p class="cfg-note">外观由设计令牌生成（§23.6）；原型仅记录选择，不做主题重绘。</p>';
  }
  if (tab === 'keys'){
    /* v3.21：快捷键卡片（对齐 src ConfigPage.BuildShortcutCard）：8 条全局命令可改键 / 恢复默认 +
     * 状态行；下方保留页内固定快捷键（不参与改键）对照表 */
    const rows = SHORTCUT_DEFAULTS.map(d => {
      const gesture = shortcutGestureOf(d.id);
      const custom = shortcutIsCustomized(d.id);
      return '<div class="sc-row' + (custom ? ' custom' : '') + '" data-shortcut="' + d.id + '">'
        + '<span class="sc-label">' + esc(d.label) + '</span>'
        + '<span class="sc-gesture mono" title="' + (custom ? '已改键（覆盖默认 ' + esc(shortcutFormat(d.key, d.mods)) + '）' : '默认键位') + '">' + esc(gesture) + '</span>'
        + '<button class="btn sc-btn" data-act="shortcut-rebind" data-id="' + d.id + '" title="点「改键」后按下新组合（Esc 取消）">改键</button>'
        + '<button class="btn sc-btn" data-act="shortcut-reset" data-id="' + d.id + '" title="恢复默认 ' + esc(shortcutFormat(d.key, d.mods)) + '" ' + (custom ? '' : 'disabled') + '>恢复默认</button>'
        + '</div>';
    }).join('');
    const status = state.shortcutStatus || shortcutSummaryText();
    return '<h5 class="dp-hint" style="margin:0">快捷键</h5>'
      + '<p class="cfg-note" style="margin:0">点「改键」后按下新组合（Esc 取消）；无修饰键的字母 / 数字键不会被接受。改键立即生效并记忆到 localStorage（模拟 %LocalAppData%\\NetLens\\ui-shortcuts.json）。</p>'
      + '<div class="sc-grid">' + rows + '</div>'
      + '<div class="sc-status' + (/^⚠/.test(status) ? ' warn' : '') + '" role="status">' + esc(status) + '</div>'
      + '<h5 class="dp-hint" style="margin:8px 0 0">页内与固定快捷键（不参与改键）</h5>'
      + '<table class="tiny-table"><thead><tr><th style="width:104px">快捷键</th><th>行为</th></tr></thead><tbody>'
      + [['F4','打开配置中心'],['F6','停止采集'],['F7','重新开始（二次确认）'],['F8 / F9','发送 / 停止发送'],
        ['Ctrl+F','字节查看器内查找'],['F3 / Shift+F3','下一处 / 上一处'],['Ctrl+Shift+B','字节与文本查看器'],['Shift+F10','上下文菜单'],['Esc','关闭当前浮层（改键时为取消）']]
        .map(([k, v]) => '<tr><td class="mono">' + k + '</td><td>' + v + '</td></tr>').join('')
      + '</tbody></table>'
      + '<p class="cfg-note">全局命令 8 条与 src UiShortcutMap 默认表一致；与其它命令冲突或非法组合在原位提示、不静默生效（CFG-2002）。</p>';
  }
  return '<p style="margin:0;font-size:12px"><b>NetLens</b> · v3.6 原型（架构 §26 工作台 + §27 会话/配置 + §28 抓包形态 + §29 三通道隔离/一页一通道/通道工具目录）</p>'
    + '<p class="cfg-note">MIT 许可：无账号体系、无会员/支付；Npcap 需用户自装，WinDivert 按 §22 合规分发。</p>'
    + '<p class="cfg-note">参考软件：Reqable / easytshark / Fatbeans Creater / Wireshark（仅借鉴交互与信息架构）。</p>'
    + '<p class="cfg-note">本页为 UI 评审用零依赖原型，不进入发布产物。</p>';
}
/* v3.13：系统进程对话框内容（获取系统进程）——
 * 顶部搜索 + 分组 chips（全部 / 桌面应用 / 后台进程 / 系统服务 / 已选）+ 全选当前 / 全选全部 / 清空；
 * 列表按进程类别分组，行内展示图标 / 名称 / 可执行文件路径 / PID / 用户 / 内存；点击行即多选切换。 */
function procDialogBody(){
  const q = state.procQuery || '', grp = state.procGroup || 'all';
  const selected = state.selectedApps;
  const list = procFilterList(grp, q, selected);
  const row = a => {
    const sel = selected.indexOf(a.id) >= 0;
    return '<button class="proc-row ' + (sel ? 'sel' : '') + '" data-act="toggle-app" data-app="' + esc(a.id) + '" role="checkbox" aria-checked="' + sel + '">'
      + '<span class="app-check ' + (sel ? 'on' : '') + '">' + ic('check', 12) + '</span>'
      + appIco(a)
      + '<span class="proc-meta"><span class="proc-name">' + esc(a.name) + (a.running ? '<span class="proc-tag">运行中</span>' : '') + '</span>'
      + '<span class="proc-path" title="' + esc(a.path || a.detail) + '">' + esc(a.path || a.detail) + '</span></span>'
      + '<span class="proc-pid">' + (a.pid ? 'PID ' + a.pid : '—') + '</span>'
      + '<span class="proc-user">' + esc(a.user || '—') + '</span>'
      + '<span class="proc-mem">' + esc(a.mem || '—') + '</span>'
      + '</button>';
  };
  const groups = PROC_KINDS.map(([k, label]) => [label, list.filter(a => procKindOf(a) === k)])
    .filter(g => g[1].length)
    .map(([label, arr]) => '<div class="proc-group"><div class="proc-group-cap">' + label + ' · ' + arr.length + '</div>' + arr.map(row).join('') + '</div>').join('');
  const chips = [['all', '全部', APPS.length]]
    .concat(PROC_KINDS.map(([k, l]) => [k, l, APPS.filter(a => procKindOf(a) === k).length]))
    .concat([['selected', '已选', selected.length]]);
  const selNames = selected.map(id => APP_BY_ID[id] ? APP_BY_ID[id].name : id);
  return '<div class="proc-bar">'
    + '<label class="search-field proc-search">' + ic('search', 13)
    + '<input data-role="proc-query" data-focus="proc-query" type="text" placeholder="搜索进程名 / PID / 路径 / 用户" value="' + esc(q) + '" autocomplete="off" aria-label="搜索系统进程"></label>'
    + '<span class="proc-chips">' + chips.map(([k, label, n]) =>
        '<button class="pchip ' + (grp === k ? 'on' : '') + '" data-act="proc-group" data-value="' + k + '">' + esc(label) + '<span class="n">' + n + '</span></button>').join('') + '</span>'
    + '<span class="proc-acts">'
    + '<button class="btn" data-act="proc-select-all" title="选中当前筛选结果里的全部进程">全选当前（' + list.length + '）</button>'
    + '<button class="btn" data-act="proc-select-all" data-value="all" title="选中系统里的全部进程">全选全部（' + APPS.length + '）</button>'
    + '<button class="btn" data-act="proc-clear" ' + (selected.length ? '' : 'disabled') + '>清空</button>'
    + '</span></div>'
    + '<div class="proc-head"><span></span><span></span><span>进程 / 可执行文件</span><span>PID</span><span>用户</span><span>内存</span></div>'
    + '<div class="proc-list" data-scroll="procs">' + (groups || '<div class="pk-empty">没有匹配「' + esc(q.trim()) + '」的系统进程</div>') + '</div>'
    + '<div class="proc-foot-note">已选 <b>' + selected.length + '</b> 个：'
    + (selNames.length ? esc(selNames.join('、')) : '未选择（应用通道采集需要至少 1 个目标）') + '</div>';
}

/* v3.21：改键捕获弹窗（对齐 src ConfigPage.CaptureAsync）：请按下新的快捷键组合，Esc 取消 */
function renderRebindDialog(){
  const r = state.rebind;
  if (!r) return '';
  return '<div class="modal-mask" data-act="shortcut-cancel" style="z-index:23"></div>'
    + '<section class="dlg rebind-dlg" role="dialog" aria-modal="true" aria-label="改键">'
    + '<div class="dlg-head">改键<button class="icon-btn" data-act="shortcut-cancel" aria-label="取消改键">' + ic('x', 13) + '</button></div>'
    + '<div class="dlg-body">'
    + '<p class="rebind-hint">请按下新的快捷键组合：<b>' + esc(r.label) + '</b></p>'
    + '<p class="dlg-note">按 <kbd>Esc</kbd> 取消；单独按 Ctrl / Shift / Alt 会被忽略；无修饰键的字母 / 数字键不会被接受。</p>'
    + '<div class="rebind-wait" aria-live="polite">' + ic('pulse', 13) + '<span>等待按键…</span></div>'
    + '</div>'
    + '<div class="dlg-foot"><span class="cfg-dirty">改键后立即生效并写入本地记忆</span>'
    + '<button class="btn" data-act="shortcut-cancel">取消（Esc）</button></div></section>';
}

/* v3.23：复杂面板弹窗（承载面 = dialog，§26.3.1「内容多且复杂 → 弹窗」）——
 * 与右侧功能坞共用同一个 renderPanelBody(id)，不存在第二套面板内容；
 * 弹窗更宽（.dlg.panel-dlg，上限 920 px）、内容在 .dlg-body 内纵向滚动，便于查看与修改。
 * 同一时刻只渲染一个模态：普通对话框（state.dialog）优先于面板弹窗（state.panelDialog）。 */
function renderPanelDialog(){
  const def = PANEL_BY_ID[state.panelDialog];
  if (!def) return '';
  /* v3.26：功能坞轻量面板「放大到弹窗」与复杂面板弹窗共用同一宿主，只在标识与脚注上区分 */
  const expanded = def.surface !== 'dialog';
  return '<div class="modal-mask" data-act="dialog-close" style="z-index:21"></div>'
    + '<section class="dlg panel-dlg" role="dialog" aria-modal="true" aria-label="' + esc(def.title) + '">'
    + '<div class="dlg-head">' + ic(def.icon, 14) + '<span class="panel-dlg-title">' + esc(def.title) + '</span>'
    + '<span class="tag">' + esc(GROUP_NAME[def.group] || def.group) + '</span>'
    + '<span class="dlg-kind" title="' + (expanded ? '由功能坞放大打开（§26.3.2）：同一份面板内容、更宽，关闭后回到功能坞原面板' : '按承载面规则（§26.3.1）：内容多且复杂的面板以弹窗打开') + '">' + (expanded ? '功能坞面板 · 放大查看' : '复杂面板 · 弹窗') + '</span>'
    + '<button class="icon-btn" data-act="dialog-close" aria-label="关闭">' + ic('x', 13) + '</button></div>'
    + '<div class="dlg-body panel-dlg-body" data-scroll="paneldlg">' + renderPanelBody(def.id) + '</div>'
    + '<div class="dlg-foot"><span class="dlg-note panel-dlg-note">' + (expanded
      ? '当前是功能坞轻量面板的放大视图（同一内容、更宽，适合长表格与清单）；Esc、点遮罩或「关闭」返回原功能坞面板。'
      : '内容较多或含编辑/对照的面板以弹窗打开，宽度按屏宽自适应（上限 920 px）；内容过长在窗口内滚动。Esc、点遮罩或「关闭」返回原右侧面板。')
    + '</span>'
    + '<button class="btn primary" data-act="dialog-close">关闭</button></div></section>';
}

function renderDialogs(){
  if (!state.dialog && !state.rebind && !state.panelDialog) return '';
  const rebind = renderRebindDialog();
  /* v3.23：没有顶层对话框时，复杂面板弹窗占用模态位（与普通对话框互斥，先关顶层再关面板弹窗） */
  if (!state.dialog) return (state.panelDialog ? renderPanelDialog() : '') + rebind;
  const mask = '<div class="modal-mask" data-act="dialog-close" style="z-index:21"></div>';
  let title = '', body = '', foot = '';
  if (state.dialog === 'capture'){
    title = '捕获配置';
    body = '<h5 class="dp-hint" style="margin:0">协议解析（关闭仅影响解析，不影响抓帧）</h5>'
      + '<div style="display:flex;flex-wrap:wrap;gap:10px">'
      + ['tcp','udp','http','https','ws'].map(k => '<label class="chk"><input type="checkbox" data-field="cap.' + k + '" ' + (CAP_CFG[k] ? 'checked' : '') + '>' + k.toUpperCase() + '</label>').join('')
      + '</div>'
      + '<h5 class="dp-hint" style="margin:6px 0 0">抓包范围</h5>'
      + '<label class="chk"><input type="radio" name="capScope" data-field="cap.scope" value="all" ' + (CAP_CFG.scope === 'all' ? 'checked' : '') + '>全部流量</label>'
      + '<label class="chk"><input type="radio" name="capScope" data-field="cap.scope" value="targets" ' + (CAP_CFG.scope === 'targets' ? 'checked' : '') + '>仅目标应用（' + state.selectedApps.length + ' 个）</label>'
      + '<label class="chk"><input type="checkbox" data-field="cap.forceTcp" ' + (CAP_CFG.forceTcp ? 'checked' : '') + '>强制 TCP（跳过 TLS 解密，不影响抓帧）</label>'
      + '<p class="dlg-note">协议勾选是解析开关；范围单选编译为 CaptureScope；保存后对新会话生效。</p>';
    foot = '<button class="btn" data-act="dialog-close">取消</button><button class="btn primary" data-act="dialog-save">保存配置</button>';
  } else if (state.dialog === 'proxy'){
    title = '代理服务器配置';
    body = dlgRow('SOCKS5', '<input class="inp" data-field="proxy.socks5" value="' + esc(PROXY_CFG.socks5) + '" aria-label="SOCKS5 监听地址">')
      + dlgRow('HTTP', '<input class="inp" data-field="proxy.http" value="' + esc(PROXY_CFG.http) + '" aria-label="HTTP 监听地址">')
      + '<label class="chk"><input type="checkbox" data-field="proxy.upstream" ' + (PROXY_CFG.upstream ? 'checked' : '') + '>启用二级代理（上游链）</label>'
      + dlgRow('上游地址', '<input class="inp" data-field="proxy.upstreamAddr" value="' + esc(PROXY_CFG.upstreamAddr) + '" aria-label="上游地址">')
      + dlgRow('跳过列表', '<input class="inp" data-field="proxy.bypass" value="' + esc(PROXY_CFG.bypass) + '" aria-label="跳过列表">')
      + '<p class="dlg-note">端口冲突会给出可操作错误（换端口/停止占用进程）；证书入口见“证书”页。</p>';
    foot = '<button class="btn" data-act="open-dialog" data-dialog="upstream">二级代理…</button>'
      + '<button class="btn" data-act="dialog-close">取消</button><button class="btn primary" data-act="dialog-save">保存</button>';
  } else if (state.dialog === 'upstream'){
    title = '二级代理';
    body = '<p class="dlg-note">支持允许/排除规则与启停；仅对经代理的流量生效。</p>'
      + UPSTREAM.map(u => '<div class="rule ' + (u.on ? '' : 'off') + '"><span class="ridx">' + u.type + '</span><span class="rn">' + esc(u.addr) + '</span>'
        + '<button class="icon-xs" data-act="upstream-toggle" data-id="' + u.id + '" aria-label="启停">' + ic(u.on ? 'stop' : 'play', 11) + '</button>'
        + '<button class="icon-xs" data-act="upstream-del" data-id="' + u.id + '" aria-label="删除">' + ic('x', 11) + '</button></div>').join('')
      + '<div class="dp-actions"><button class="btn" data-act="upstream-add">添加二级代理</button></div>';
    foot = '<button class="btn" data-act="open-dialog" data-dialog="proxy">返回</button><button class="btn primary" data-act="dialog-close">完成</button>';
  } else if (state.dialog === 'nic'){
    /* v3.2：网卡与 BPF 过滤器（Wireshark 式） */
    title = '网卡与捕获过滤器';
    const rows = NICS.map(n => '<tr class="' + (n.id === state.nicId ? 'on' : '') + '" data-act="nic-select" data-id="' + n.id + '">'
      + '<td><b>' + esc(n.name) + '</b><div class="mono" style="font-size:9.5px;color:var(--tk-muted)">' + esc(n.desc) + ' · ' + esc(n.note) + '</div></td>'
      + '<td class="mono">' + esc(n.ipv4) + '<br><span style="font-size:9.5px;color:var(--tk-muted)">' + esc(n.mac) + '</span></td>'
      + '<td>' + (n.up ? '<span class="tag" style="height:15px;font-size:8.5px">在线</span>' : '<span class="tag" style="height:15px;font-size:8.5px">未连接</span>') + '</td></tr>').join('');
    body = '<table class="tiny-table nic-table"><thead><tr><th>接口</th><th style="width:150px">地址</th><th style="width:52px">状态</th></tr></thead><tbody>' + rows + '</tbody></table>'
      + '<div style="display:flex;flex-wrap:wrap;gap:10px;margin:8px 0 4px">'
      + '<label class="chk"><input type="checkbox" data-field="nic.promisc" ' + (NIC_CFG.promisc ? 'checked' : '') + '>混杂模式</label>'
      + '<label class="chk"><input type="checkbox" data-field="nic.immediate" ' + (NIC_CFG.immediate ? 'checked' : '') + '>立即模式</label>'
      + '<label class="chk">快照 <select class="inp" style="width:96px" data-field="nic.snaplen">'
      + [65535, 262144, 1048576].map(v => '<option value="' + v + '" ' + (NIC_CFG.snaplen === v ? 'selected' : '') + '>' + (v / 1024) + ' KB</option>').join('')
      + '</select></label>'
      + '<label class="chk">缓冲 <select class="inp" style="width:80px" data-field="nic.buffer">'
      + [32, 64, 128, 256].map(v => '<option value="' + v + '" ' + (NIC_CFG.buffer === v ? 'selected' : '') + '>' + v + ' MB</option>').join('')
      + '</select></label></div>'
      + dlgRow('BPF 过滤器', '<input class="inp mono" data-field="nic.bpf" value="' + esc(NIC_CFG.bpf) + '" placeholder="留空 = 全部流量" aria-label="BPF 过滤器">')
      + '<div class="proto-ctx">' + BPF_PRESETS.map(([k, label, expr]) =>
        '<button class="pctx ' + (NIC_CFG.bpfPreset === k ? 'on' : '') + '" data-act="bpf-preset" data-value="' + k + '" title="' + esc(expr || '空过滤器') + '">' + esc(label) + '</button>').join('') + '</div>'
      + '<p class="dlg-note">' + esc(BPF_FIELDS) + '。过滤器在驱动层生效；语法错误拒绝启动（NIC-2001），不影响其他配置保存。</p>';
    foot = '<button class="btn" data-act="dialog-close">取消</button><button class="btn primary" data-act="nic-apply">应用</button>';
  } else if (state.dialog === 'procs'){
    /* v3.13：获取系统进程——搜索 / 分组 / 单选或多选 / 全选全部，应用后进入应用通道抓包 */
    title = '系统进程';
    const total = APPS.length, running = APPS.filter(a => a.running).length;
    body = '<div class="proc-sum">'
      + '<span>获取系统进程：共 <b>' + total + '</b> 个 · 运行中 <b>' + running + '</b> 个 · 更新于 <b>' + esc(state.procFetched || '—') + '</b></span>'
      + '<button class="sbtn" data-act="proc-refresh" title="重新枚举系统进程（原型示意）">' + ic('refresh', 12) + '重新获取</button>'
      + '</div>' + procDialogBody();
    foot = '<button class="btn" data-act="dialog-close">取消</button>'
      + '<button class="btn primary" data-act="apply-apps" ' + (state.selectedApps.length ? '' : 'disabled') + '>开始定向抓包（' + state.selectedApps.length + '）</button>';
  } else if (state.dialog === 'sessions'){
    /* v3.3 会话管理：会话绑定通道（网卡/应用/Web），切换会话 = 切通道 + 换数据；历史会话只读 */
    title = '会话管理';
    const cur = curSession();
    const chRow = CAPTURE_MODES.map(([k, l]) => '<span class="tag" style="margin-right:4px">' + l + ' ' + channelSessions(k).length + ' 会话 · '
      + (k === state.captureMode ? (state.capturing ? '采集中' : '已停') : (CHANNELS[k].capturing ? '采集中' : '已停')) + '</span>').join('');
    const rows = SESSIONS.map(s => {
      const st = SESS_STATUS[s.status] || SESS_STATUS.closed;
      const on = s.id === state.sessionId;
      const ro = s.status !== 'active';
      return '<tr class="' + (on ? 'on' : '') + '" data-act="sess-switch" data-id="' + s.id + '">'
        + '<td>' + esc(s.name) + (on ? ' <span class="tag" style="height:15px;font-size:8.5px;padding:0 5px">当前</span>' : '') + '</td>'
        + '<td><span class="tag" style="height:15px;font-size:8.5px">' + MODE_LABEL[s.mode] + '</span></td>'
        + '<td class="mono">' + esc(s.started) + '</td>'
        + '<td class="mono">' + s.packs.length.toLocaleString('en-US') + '</td>'
        + '<td class="mono">' + fmtSize(s.size) + '</td>'
        + '<td><span class="stt ' + st.cls + '">' + st.label + '</span>' + (ro ? '<span class="tag" style="height:15px;font-size:8.5px;margin-left:4px">只读</span>' : '') + '</td>'
        + '<td style="text-align:right"><button class="row-act" data-act="sess-export-id" data-id="' + s.id + '">导出</button>'
        + '<button class="row-act" data-act="sess-del" data-id="' + s.id + '" ' + (on || SESSIONS.length < 2 ? 'disabled' : '') + '>删除</button></td></tr>';
    }).join('');
    body = dlgRow('当前会话', '<input class="inp" data-role="sess-name" data-focus="sess-name" value="' + esc(cur.name) + '" aria-label="当前会话名称">')
      + dlgRow('通道', chRow)
      + '<table class="tiny-table sess-table"><thead><tr><th>会话</th><th style="width:40px">通道</th><th style="width:44px">开始</th><th style="width:46px">包</th><th style="width:58px">大小</th><th style="width:78px">状态</th><th style="width:88px"></th></tr></thead><tbody>' + rows + '</tbody></table>'
      + '<p class="cfg-note">每条会话只属于一个通道；切换会话会同时切换抓包通道，其他通道的采集与数据不受影响。历史会话（已结束 / 未保存）只读：不能启停、清空或改包。</p>';
    foot = '<button class="btn" data-act="sess-import">导入…</button>'
      + '<button class="btn" data-act="sess-new">在' + MODE_LABEL[state.captureMode] + '通道新建</button>'
      + '<button class="btn primary" data-act="dialog-close">完成</button>';
  } else if (state.dialog === 'config'){
    /* v3.1 配置中心：左页签 + 右表单（移动端横向页签）；脏标记 + 保存 / 恢复默认 */
    title = '配置中心';
    const mobile = !META[state.platform].desktop;
    const tabs = CFG_TABS.map(([k, l]) => '<button class="cfg-tab ' + (state.cfgTab === k ? 'on' : '') + '" data-act="cfg-tab" data-value="' + k + '">' + l + '</button>').join('');
    body = mobile
      ? '<div class="cfg-tabs h">' + tabs + '</div><div class="cfg-pane">' + cfgPane(state.cfgTab) + '</div>'
      : '<div class="cfg-wrap"><div class="cfg-tabs">' + tabs + '</div><div class="cfg-pane">' + cfgPane(state.cfgTab) + '</div></div>';
    foot = '<span class="cfg-dirty">' + (state.cfgDirty ? '<b>●</b>有未保存修改' : '已保存') + '</span>'
      + '<button class="btn" data-act="cfg-reset">恢复默认</button>'
      + '<button class="btn" data-act="dialog-close">取消</button>'
      + '<button class="btn primary" data-act="cfg-save">保存</button>';
  } else if (state.dialog === 'http-response'){
    /* v3.21：发送器 · 响应查看（对齐 src ComposerPanel.ShowResponse：只读窗口，状态行 / 响应头 / 正文预览） */
    title = '发送器 · 响应查看';
    const last = HTTP_SENDER.last;
    body = last
      ? '<div class="resp-view mono">' + esc(httpResponseText(last)) + '</div>'
        + '<p class="dlg-note">只读窗口：响应只保存在本次内存，不写入日志或会话；正文预览按上限截断时会标注。</p>'
      : '<p class="dlg-note">还没有可查看的响应：先点「发送」并成功收到回包。</p>';
    foot = '<button class="btn" data-act="http-resp-copy" ' + (last ? '' : 'disabled') + '>复制全部</button>'
      + '<button class="btn primary" data-act="dialog-close">关闭</button>';
  } else {
    title = '关于 NetLens';
    body = '<p style="margin:0;font-size:12px"><b>NetLens</b> · v3.6 原型（架构 §26 工作台 + §27 会话/配置 + §28 抓包形态 + §29 三通道隔离/一页一通道/通道工具目录）</p>'
      + '<p class="dlg-note">MIT 许可：无账号体系、无会员/支付；Npcap 需用户自装，WinDivert 按 §22 合规分发。</p>'
      + '<p class="dlg-note">参考软件：Reqable / easytshark / Fatbeans Creater / Wireshark（仅借鉴交互与信息架构）。</p>'
      + '<p class="dlg-note">本页为 UI 评审用零依赖原型，不进入发布产物。</p>';
    foot = '<button class="btn primary" data-act="dialog-close">关闭</button>';
  }
  const wide = state.dialog === 'config' || state.dialog === 'sessions' || state.dialog === 'nic' || state.dialog === 'procs' || state.dialog === 'http-response';
  return mask + '<section class="dlg' + (wide ? ' wide' : '') + (state.dialog === 'procs' ? ' procs' : '') + '" role="dialog" aria-modal="true" aria-label="' + esc(title) + '">'
    + '<div class="dlg-head">' + esc(title) + '<button class="icon-btn" data-act="dialog-close" aria-label="关闭">' + ic('x', 13) + '</button></div>'
    + '<div class="dlg-body">' + body + '</div><div class="dlg-foot">' + foot + '</div></section>' + rebind;
}
