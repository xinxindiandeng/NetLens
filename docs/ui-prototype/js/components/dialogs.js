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
      + '<div class="dp-actions"><button class="btn" data-act="toast" data-msg="原型示意：打开证书管理（平台证书安装流程见 §23）">证书管理…</button></div>'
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
    return '<table class="tiny-table"><thead><tr><th style="width:104px">快捷键</th><th>行为</th></tr></thead><tbody>'
      + [['F4','打开配置中心'],['F5','开始采集'],['F6','停止采集'],['F7','重新开始（二次确认）'],['F8 / F9','发送 / 停止发送'],
        ['Ctrl+K','搜索（包 / 规则 / 应用）'],['Ctrl+Shift+B','字节与文本查看器'],['Shift+F10','上下文菜单'],['Esc','关闭当前浮层']]
        .map(([k,v]) => '<tr><td class="mono">' + k + '</td><td>' + v + '</td></tr>').join('')
      + '</tbody></table>'
      + '<p class="cfg-note">改键后续版本提供；与系统快捷键冲突时以系统为准并提示（CFG-2002）。</p>';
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

function renderDialogs(){
  if (!state.dialog) return '';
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
  } else {
    title = '关于 NetLens';
    body = '<p style="margin:0;font-size:12px"><b>NetLens</b> · v3.6 原型（架构 §26 工作台 + §27 会话/配置 + §28 抓包形态 + §29 三通道隔离/一页一通道/通道工具目录）</p>'
      + '<p class="dlg-note">MIT 许可：无账号体系、无会员/支付；Npcap 需用户自装，WinDivert 按 §22 合规分发。</p>'
      + '<p class="dlg-note">参考软件：Reqable / easytshark / Fatbeans Creater / Wireshark（仅借鉴交互与信息架构）。</p>'
      + '<p class="dlg-note">本页为 UI 评审用零依赖原型，不进入发布产物。</p>';
    foot = '<button class="btn primary" data-act="dialog-close">关闭</button>';
  }
  const wide = state.dialog === 'config' || state.dialog === 'sessions' || state.dialog === 'nic' || state.dialog === 'procs';
  return mask + '<section class="dlg' + (wide ? ' wide' : '') + (state.dialog === 'procs' ? ' procs' : '') + '" role="dialog" aria-modal="true" aria-label="' + esc(title) + '">'
    + '<div class="dlg-head">' + esc(title) + '<button class="icon-btn" data-act="dialog-close" aria-label="关闭">' + ic('x', 13) + '</button></div>'
    + '<div class="dlg-body">' + body + '</div><div class="dlg-foot">' + foot + '</div></section>';
}
