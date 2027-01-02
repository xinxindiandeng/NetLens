/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 通用工具与原子组件：转义/格式化/图标/徽标/令牌应用/详情投影
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function esc(s){
  return String(s).replace(/[&<>"']/g, c => ({ '&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;' }[c]));
}
function cap(s){ return s.charAt(0).toUpperCase() + s.slice(1); }
function fmtLen(n){ return n.toLocaleString('en-US') + ' B'; }
function fmtSize(n){ return n >= 1048576 ? (n / 1048576).toFixed(1) + ' MB' : Math.round(n / 1024) + ' KB'; }
function clockNow(){ const d = new Date(); const p = n => String(n).padStart(2, '0'); return p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds()); }
function curSession(){ return SESSIONS.find(s => s.id === state.sessionId) || SESSIONS[0]; }
const SESS_STATUS = { active:{ label:'进行中', cls:'stt-pass' }, closed:{ label:'已结束', cls:'stt-sent' }, dirty:{ label:'未保存', cls:'stt-mod' } };
function appOf(pkt){ return pkt.app ? (APP_BY_ID[pkt.app] || UNKNOWN_APP) : UNKNOWN_APP; }

/* 轻量内联 SVG 图标（16 viewBox，描边跟随 currentColor） */
const ICONS = {
  pulse:'<polyline points="1.5 8 5 8 6.4 4.2 9 11.8 10.4 8 14.5 8"/>',
  apps:'<rect x="2" y="2" width="5" height="5" rx="1.2"/><rect x="9" y="2" width="5" height="5" rx="1.2"/><rect x="2" y="9" width="5" height="5" rx="1.2"/><rect x="9" y="9" width="5" height="5" rx="1.2"/>',
  diag:'<path d="M2.2 13V9.2M6 13V5.4M9.8 13V7.2M13.6 13V3.2"/>',
  clock:'<circle cx="8" cy="8" r="5.6"/><path d="M8 5v3.2l2.1 1.3"/>',
  sliders:'<path d="M2 5h6.5M12.5 5H14M2 11h1.5M7.5 11H14"/><circle cx="10.4" cy="5" r="1.6"/><circle cx="5.5" cy="11" r="1.6"/>',
  cube:'<path d="M8 1.8l5 2.8v6.6l-5 2.8-5-2.8V4.6l5-2.8z"/><path d="M3 4.6L8 7.4l5-2.8M8 7.4V14"/>',
  gear:'<circle cx="8" cy="8" r="2.1"/><path d="M8 1.8v1.7M8 12.5v1.7M1.8 8h1.7M12.5 8h1.7M3.6 3.6l1.2 1.2M11.2 11.2l1.2 1.2M12.4 3.6l-1.2 1.2M4.8 11.2l-1.2 1.2"/>',
  search:'<circle cx="7" cy="7" r="4.3"/><path d="M10.2 10.2L14 14"/>',
  plus:'<path d="M8 3.2v9.6M3.2 8h9.6"/>',
  x:'<path d="M3.6 3.6l8.8 8.8M12.4 3.6l-8.8 8.8"/>',
  check:'<path d="M3.2 8.4l3.1 3.1 6.5-6.8"/>',
  play:'<path d="M5 3.4l7.6 4.6L5 12.6V3.4z" fill="currentColor" stroke="none"/>',
  stop:'<rect x="4" y="4" width="8" height="8" rx="1.4" fill="currentColor" stroke="none"/>',
  more:'<circle cx="3.4" cy="8" r="1.15" fill="currentColor" stroke="none"/><circle cx="8" cy="8" r="1.15" fill="currentColor" stroke="none"/><circle cx="12.6" cy="8" r="1.15" fill="currentColor" stroke="none"/>',
  chevron:'<path d="M6 3.6L10.4 8 6 12.4"/>',
  menu:'<path d="M2.5 4h11M2.5 8h11M2.5 12h11"/>',
  share:'<path d="M8 10.5V2.2M5 5.2l3-3 3 3M3 9.2v3.6h10V9.2"/>',
  send:'<path d="M2 8l11-5-3.2 11L7 10.2 2 8z"/><path d="M7 10.2L13 3"/>',
  /* v3.13：左侧列表显示/隐藏、刷新系统进程 */
  panel:'<rect x="1.8" y="2.6" width="12.4" height="10.8" rx="2"/><path d="M6 2.6v10.8"/>',
  refresh:'<path d="M13.2 8a5.2 5.2 0 1 1-1.5-3.7"/><path d="M13.4 2.2v3.1h-3.1"/>',
  /* v3.14：命令面板「切换主题」 */
  sun:'<circle cx="8" cy="8" r="2.9"/><path d="M8 1.6v1.8M8 12.6v1.8M1.6 8h1.8M12.6 8h1.8M3.5 3.5l1.3 1.3M11.2 11.2l1.3 1.3M12.5 3.5l-1.3 1.3M4.8 11.2l-1.3 1.3"/>',
  /* v3.26：功能坞面板「放大到弹窗」 */
  expand:'<path d="M9.6 2.4h4v4M13.6 2.4L8.9 7.1M6.4 13.6h-4v-4M2.4 13.6l4.7-4.7"/>'
};
function ic(name, size){
  const s = size || 16;
  return '<svg width="' + s + '" height="' + s + '" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + (ICONS[name] || '') + '</svg>';
}
function wcIcon(name){
  const d = name === 'min'  ? '<path d="M1 5h8" stroke="currentColor" stroke-width="1"/>'
          : name === 'max' ? '<rect x="1.5" y="1.5" width="7" height="7" fill="none" stroke="currentColor" stroke-width="1"/>'
          : '<path d="M1.2 1.2l7.6 7.6M8.8 1.2l-7.6 7.6" stroke="currentColor" stroke-width="1"/>';
  return '<svg width="10" height="10" viewBox="0 0 10 10" aria-hidden="true">' + d + '</svg>';
}
function appIco(app, size){
  return '<span class="app-ico ' + (size === 'sm' ? 'sm' : '') + '" style="--ic:' + app.color + '">' + esc(app.glyph) + '</span>';
}
function ownerBadge(owner){
  return '<span class="owner own-' + owner + '">' + OWNER_LABEL[owner] + '</span>';
}

/* v3.15：主题偏好 → 实际主题（light | dark；system 跟随 prefers-color-scheme） */
const THEME_PREFS = [['light', '亮色'], ['dark', '暗色'], ['system', '跟随系统']];
function resolveTheme(){
  if (state.themePref === 'system'){
    const dark = (typeof window !== 'undefined' && window.matchMedia) ? window.matchMedia('(prefers-color-scheme: dark)').matches : false;
    state.theme = dark ? 'dark' : 'light';
  } else {
    state.theme = state.themePref === 'dark' ? 'dark' : 'light';
  }
  return state.theme;
}
function themePrefLabel(pref){ const f = THEME_PREFS.find(x => x[0] === (pref || state.themePref)); return f ? f[1] : '亮色'; }
/* 外壳「主题」按钮：亮色 → 暗色 → 跟随系统 三态循环 */
function cycleTheme(){
  const i = THEME_PREFS.findIndex(x => x[0] === state.themePref);
  state.themePref = THEME_PREFS[(i + 1) % THEME_PREFS.length][0];
  render();
  toast(state.themePref === 'system'
    ? '主题：跟随系统（当前' + (state.theme === 'dark' ? '暗色' : '亮色') + '）'
    : '主题：' + themePrefLabel(state.themePref));
}
/* 将当前平台/主题令牌写入 :root CSS 变量（原型唯一注入点）；v3.15：叠加强调色预设 */
function applyTokens(){
  const p = state.platform, t = resolveTheme(), tk = tokensOf(p, t, state.accent), m = META[p];
  const root = document.documentElement;
  for (const k in TOKEN_VAR) root.style.setProperty(TOKEN_VAR[k], tk[k]);
  const st = STATUS[t];
  for (const k in STATUS_VAR) root.style.setProperty(STATUS_VAR[k], st[k]);
  root.style.setProperty('--font-ui', m.font);
  root.style.setProperty('--font-mono', m.mono);
  root.style.setProperty('--card-radius', m.cardRadius);
  root.style.setProperty('--ctrl-radius', m.ctrlRadius);
  root.style.setProperty('--pill-radius', m.pillRadius);
  root.style.setProperty('--btn-radius', m.btnRadius);
  root.style.setProperty('--check-radius', m.checkRadius);
  root.style.setProperty('--row-h', m.rowH);
  root.style.setProperty('--win-radius', m.winRadius);
  root.style.setProperty('--dlg-radius', m.dlgRadius);
  root.style.setProperty('--search-radius', m.searchRadius);
  root.style.setProperty('--card-shadow', m.cardShadow);
  root.dataset.platform = p;
  root.dataset.theme = t;
}

/* =========================================================================
 * 6. 归属依据文案（按平台区分，展示“平台差异只在 Modules.Platform”）
 * ========================================================================= */
function ownerExplain(p, pkt){
  const app = appOf(pkt);
  const owner = OWNER_LABEL[pkt.owner];
  if (pkt.owner === 'unknown'){
    if (p === 'android') return 'VpnService TUN 仅见 IP 层；mDNS 组播（224.0.0.251:5353）无 UID 关联，getConnectionOwnerUid 返回空 → Unknown，AttributionGate 等待 150ms 后按序释放。';
    if (p === 'ios') return '远程 CoreHost 未匹配到进程（OwnerPidHint 缺失），按 Unknown 展示；本机不做归属推断。';
    if (p === 'harmonyos') return 'CoreHost 未匹配到进程（设备侧仅上报元数据），按 Unknown 展示；AttributionGate 150ms 后按序释放。';
    return 'mDNS 组播 224.0.0.251:5353，FlowOwnerTable 未命中且无 OwnerPidHint → Unknown；AttributionGate 队首等待 150ms 后按序释放。';
  }
  if (pkt.owner === 'inferred'){
    return '仅见目标端口 443 且域名后缀匹配更新服务（DNS/SRV 提示），没有进程级证据 → Inferred（不参与 Exact/High 统计口径）。';
  }
  switch (p){
    case 'windows': return 'WinDivert FLOW 事件（pid=' + app.pid + '）写入 FlowOwnerTable，5 元组命中后经 OS 端点表（GetExtendedTcpTable）校验 → ' + owner + '。';
    case 'linux': return 'AF_PACKET 抓包后经 /proc/net/tcp 与 /proc/' + app.pid + '/fd 反查 socket inode，命中 pid=' + app.pid + ' → ' + owner + '。';
    case 'macos': return 'BPF 抓包，libproc 读取 pid=' + app.pid + ' 的 socket 列表并按 5 元组匹配 → ' + owner + '。';
    case 'android': return 'VpnService TUN 捕获，getConnectionOwnerUid(uid=10214) 映射到 ' + app.name + '（UID → 包名）→ ' + owner + '；短连接/UDP 可能落 Unknown。';
    case 'ios': return '远程 CoreHost 归属：宿主 CaptureSequencer 统一赋 Sequence，并按 5 元组复核归属 → ' + owner + '（本机不做解析/归属）。';
    case 'harmonyos': return 'CoreHost 归属：RemoteCoreSession 上传包元数据（附源侧序号），宿主 FlowOwnerTable 校验 5 元组 → ' + owner + '。';
    default: return owner;
  }
}
function ownerSource(pkt){
  switch (pkt.owner){
    case 'exact': return 'FLOW · PID 校验';
    case 'high': return 'SOCKET · 5 元组';
    case 'inferred': return '域名后缀推断';
    default: return '未解析';
  }
}

/* =========================================================================
 * 7. 详情（桌面右侧面板 / 移动底部抽屉 共用片段）
 * ========================================================================= */
function detailTags(pkt){
  return '<div class="detail-tags">' + ownerBadge(pkt.owner)
    + (pkt.late ? '<span class="late-tag">迟到 +' + pkt.lateMs + 'ms</span>' : '')
    + '<span class="tag">' + esc(pkt.stack) + '</span><span class="tag">出站</span></div>';
}
function detailKv(pkt){
  const app = appOf(pkt);
  return '<dl class="kv">'
    + '<dt>应用</dt><dd>' + esc(app.name) + '</dd>'
    + '<dt>归属</dt><dd>' + OWNER_LABEL[pkt.owner] + '</dd>'
    + '<dt>归属来源</dt><dd>' + esc(ownerSource(pkt)) + '</dd>'
    + '<dt>源</dt><dd class="mono">' + esc(pkt.src) + '</dd>'
    + '<dt>目的</dt><dd class="mono">' + esc(pkt.dst) + '</dd>'
    + '<dt>协议栈</dt><dd>' + esc(pkt.stack) + '</dd>'
    + '<dt>长度</dt><dd>' + fmtLen(pkt.len) + '</dd>'
    + '<dt>时间</dt><dd class="mono">' + pkt.time + '</dd>'
    + '</dl>';
}
function detailNote(pkt){
  return '<div class="detail-note"><h4>归属依据</h4><p>' + esc(ownerExplain(state.platform, pkt)) + '</p></div>';
}
function detailActions(pkt){
  return '<div class="detail-actions">'
    + '<button class="btn primary" data-act="open-bin" data-id="' + pkt.seq + '" style="flex:1 0 100%;display:inline-flex;align-items:center;justify-content:center;gap:5px">' + ic('cube', 13) + '查看二进制与文本</button>'
    + '<button class="btn" data-act="open-bin" data-id="' + pkt.seq + '">添加备注</button>'
    + '<button class="btn" data-act="toast" data-msg="AI 协助分析（§12）：需在设置里配置模型；不可用时降级为离线特性解读，原型未建模">AI 分析</button>'
    + '<button class="btn" data-act="panel" data-value="editpkt">改包草案</button>'
    + '</div>';
}

/* v3.22：TCP 序列表（演示模拟）——按端点对从当前会话 PACKETS 取同一流，交给纯函数 tcpSeqRows 逐包推进相对 seq/ack。
 * 渲染成可点击的表格：点行即选中该包（select-packet），详情 / 协议树随之切换。 */
function tcpSeqViewOf(pkt){
  if (!pkt || typeof tcpSeqCapable !== 'function' || !tcpSeqCapable(pkt)) return null;
  const key = tcpFlowKey(pkt);
  const flow = tcpFlowPackets(PACKETS, key);
  const rows = tcpSeqRows(flow, key);
  let cur = -1;
  for (let i = 0; i < rows.length; i++){ if (rows[i].pkt === pkt || rows[i].pkt.seq === pkt.seq){ cur = i; break; } }
  return { key:key, rows:rows, cur:cur, summary:tcpSeqSummary(rows) };
}
function tcpSeqRowOf(pkt){
  const v = tcpSeqViewOf(pkt);
  return v && v.cur >= 0 ? v.rows[v.cur] : null;
}
function tcpSeqTable(pkt){
  if (!pkt || typeof tcpSeqCapable !== 'function') return '';
  if (!tcpSeqCapable(pkt)){
    return '<div class="seq-wrap seq-empty"><b>TCP 序列表</b><p>当前包不是 TCP 报文（' + esc(pkt.proto || '—') + '）：UDP / QUIC / ARP / ICMP 等无 TCP 序列号。</p></div>';
  }
  const v = tcpSeqViewOf(pkt);
  if (!v || !v.rows.length) return '';
  if (v.cur < 0) v.cur = 0;
  const MAX = 24;
  const start = v.rows.length > MAX ? Math.max(0, Math.min(v.cur - Math.floor(MAX / 2), v.rows.length - MAX)) : 0;
  const slice = v.rows.slice(start, start + MAX);
  const sm = v.summary;
  const range = v.rows.length > MAX ? ' · 显示第 ' + (start + 1) + '–' + (start + slice.length) + ' 行（共 ' + v.rows.length + ' 行）' : '';
  const head = '<div class="seq-head"><b>TCP 序列表</b><span class="tag">相对序号</span><span class="seq-flow mono" title="' + esc(v.key) + '">' + esc(v.key) + '</span></div>';
  const sum = '<div class="seq-sum">' + v.rows.length + ' 个 TCP 包 · 重传 ' + sm.retrans + ' · 乱序 ' + sm.ooo + ' · 补缺口 ' + sm.fill
    + ' · 零窗口 ' + sm.zero + ' · 窗口更新 ' + sm.winupd + range + '</div>';
  const rows = slice.map((r, i) => {
    const on = (start + i) === v.cur;
    return '<tr class="seq-row' + (on ? ' on' : '') + '" data-act="select-packet" data-id="' + r.pkt.seq + '" title="点击选中包 #' + r.pkt.seq + '">'
      + '<td class="mono">' + r.index + '</td>'
      + '<td class="mono">#' + r.pkt.seq + '</td>'
      + '<td class="mono">' + r.relSeq + '</td>'
      + '<td class="mono">' + r.relAck + '</td>'
      + '<td class="mono">' + r.payload + '</td>'
      + '<td class="mono">' + r.win + '</td>'
      + '<td class="mono">' + esc(r.flags) + '</td>'
      + '<td>' + (r.marks.length ? '<span class="seq-mark sm-' + r.markKey + '">' + esc(r.markText) + '</span>' : '正常') + '</td>'
      + '</tr>';
  }).join('');
  const table = '<table class="tiny-table seq-table" aria-label="TCP 序列表">'
    + '<thead><tr><th style="width:26px">#</th><th style="width:52px">包</th><th style="width:64px">相对 Seq</th><th style="width:64px">相对 Ack</th>'
    + '<th style="width:46px">载荷</th><th style="width:56px">窗口</th><th style="width:54px">标志</th><th>标记</th></tr></thead>'
    + '<tbody>' + rows + '</tbody></table>';
  const note = '<div class="seq-note">相对序号以每方向首包为 0；重传 / 乱序 / 零窗口为演示模拟（正式实现取协议树真实 seq/ack，见 §23 与工具箱「序列号分析」）。</div>';
  return '<div class="seq-wrap">' + head + sum + '<div class="seq-scroll">' + table + '</div>' + note + '</div>';
}
