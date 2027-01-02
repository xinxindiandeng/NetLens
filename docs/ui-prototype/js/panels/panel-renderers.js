/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 面板内容渲染（详情/封包/统计/规则/发送/取值/比对/工具/日志/服务/解码/主页）
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function ruleList(kind, withCond){
  const rows = RULE_DB[kind] || [];
  if (!rows.length) return '<p class="dp-hint">暂无规则。点击“添加规则”创建；空条件不可启用。</p>';
  return rows.map((r, i) => '<div class="rule ' + (r.on ? '' : 'off') + '">'
    + '<span class="ridx">' + (i + 1) + '</span>'
    + '<span class="rn" title="' + esc(r.cond) + '">' + esc(r.name) + ' · ' + esc(withCond === 'redirect' ? r.act : r.cond) + '</span>'
    + '<button class="icon-xs" data-act="rule-toggle" data-kind="' + kind + '" data-id="' + r.id + '" title="' + (r.on ? '停用' : '启用') + '" aria-label="启用/停用">' + ic(r.on ? 'stop' : 'play', 11) + '</button>'
    + '<button class="icon-xs" data-act="rule-del" data-kind="' + kind + '" data-id="' + r.id + '" title="删除规则" aria-label="删除">' + ic('x', 11) + '</button>'
    + '</div>').join('');
}
function rulePanel(kind, title, hint, withCond, extraKpis){
  const rows = RULE_DB[kind] || [];
  const on = rows.filter(r => r.on).length;
  return '<h4 class="dp-title">' + esc(title) + '<span class="tag">' + on + ' 启用</span></h4>'
    + kpiRow([['规则', rows.length], ['启用', on], ['停用', rows.length - on]].concat(extraKpis || []))
    + '<p class="dp-hint">' + esc(hint) + '</p>'
    + '<div class="dp-actions">'
    + '<button class="btn primary" data-act="rule-add" data-kind="' + kind + '">添加规则</button>'
    + '<button class="btn" data-act="rule-io" data-kind="' + kind + '">导出</button>'
    + '<button class="btn" data-act="rule-io-in" data-kind="' + kind + '">导入</button>'
    + '</div>'
    + '<div class="dp-sec">' + ruleList(kind, withCond) + '</div>';
}

/* —— 面板 1：详情 —— */
function panelDetail(){
  const pkt = PACKETS.find(x => x.seq === state.detailId);
  if (state.detailId == null || !pkt) return '<h4 class="dp-title">详情</h4><p class="dp-hint">在列表中选择一条包，这里显示归属依据与后续操作。</p>';
  return '<h4 class="dp-title">包 #' + pkt.seq
    + '<button class="icon-btn" style="margin-left:auto" data-act="close-detail" aria-label="关闭详情">' + ic('x', 12) + '</button></h4>'
    + kpiRow([['长度', fmtLen(pkt.len)], ['方向', pkt.dir === 'in' ? '入站' : '出站'],
        ['归属', OWNER_LABEL[pkt.owner] || pkt.owner], ['状态', (PKT_STATUS[pkt.status] || PKT_STATUS.pass).label]])
    + detailTags(pkt) + detailKv(pkt) + detailNote(pkt) + tcpSeqTable(pkt) + detailActions(pkt);
}

/* —— 面板 2：封包（五页签）—— */
function panelPacket(){
  const pkt = PACKETS.find(x => x.seq === state.detailId) || PACKETS[0];
  const tab = state.pktTab || 'bytes';
  const head = '<h4 class="dp-title">封包 #' + pkt.seq + '<span class="tag">' + esc(pkt.proto) + '</span></h4>'
    + kpiRow([['长度', fmtLen(pkt.len)], ['方向', pkt.dir === 'in' ? '入站' : '出站'], ['归属', OWNER_LABEL[pkt.owner] || pkt.owner]])
    + seg([['bytes','字节流'],['parse','解析'],['text','文本'],['xml','Xml'],['json','Json']], tab, 'pkt-tab');
  let body = '';
  if (tab === 'bytes'){
    const view = resolveView(pkt);
    const hex = view.data.slice(0, 48).map(b => b.toString(16).toUpperCase().padStart(2, '0')).join(' ');
    body = '<div class="tool-out">' + esc(hex) + (view.data.length > 48 ? ' …' : '') + '</div>'
      + '<div class="dp-actions"><button class="btn primary" data-act="open-bin" data-id="' + pkt.seq + '">打开字节查看器</button></div>'
      + '<p class="dp-hint">行号/字节标尺、查找、选区备注与 Hex↔文本联动见 §24（Ctrl+Shift+B 直达）。</p>';
  } else if (tab === 'parse'){
    body = '<table class="tiny-table"><thead><tr><th style="width:56px">层</th><th>字段</th><th style="width:78px">值</th></tr></thead><tbody>'
      + [['帧','接口 / 方向', pkt.stack],['IP','源 → 目的', pkt.src + ' → ' + pkt.dst],['传输','协议 / 长度', pkt.proto + ' / ' + pkt.len + ' B'],['应用','方法 / 路径', (pkt.method || '—') + ' ' + pkt.url],['归属','证据强度', OWNER_LABEL[pkt.owner]]]
        .map(r => '<tr><td>' + esc(r[0]) + '</td><td>' + esc(r[1]) + '</td><td class="mono">' + esc(r[2]) + '</td></tr>').join('')
      + '</tbody></table><p class="dp-hint">解析失败不抛异常：显示原文与原因（§26.4.2）。</p>';
  } else if (tab === 'text'){
    const view = resolveView(pkt);
    body = '<div class="tool-out">' + esc(textOfSlice(view.data.slice(0, 160), view.effKey)) + '</div><p class="dp-hint">编码回退顺序 Auto → 严格 UTF-8 → Latin-1（失败标注）。</p>';
  } else if (tab === 'xml'){
    body = '<p class="dp-hint">当前载荷不是 XML（未匹配 &lt;?xml 或根元素）。</p><div class="tool-out">' + esc('<' + '?xml version="1.0"?>' ) + '\n&lt;!-- 原型示意：可解析时格式化为缩进树 --&gt;</div>';
  } else {
    body = '<p class="dp-hint">当前载荷不是 JSON（解析失败显示原因与偏移）。</p><div class="tool-out">' + esc('{\n  "proto": "' + pkt.proto + '",\n  "len": ' + pkt.len + ',\n  "url": "' + pkt.url + '"\n}') + '</div>';
  }
  return head + body;
}

/* —— 面板 3：数据流量 —— */
function panelStats(){
  const period = state.statsPeriod || '1s';
  const mode = state.statsMode || 'total';
  const series = STATS_SERIES[period] || STATS_SERIES['1s'];
  const max = Math.max.apply(null, series);
  const chart = '<div class="chart">' + series.map((v, i) => '<i class="' + (i % 2 ? 'r' : '') + '" style="height:' + Math.max(2, Math.round(v / max * 100)) + '%" title="' + v + ' 包/桶"></i>').join('') + '</div>';
  const byApp = {};
  PACKETS.forEach(p => { const k = appOf(p).name; byApp[k] = (byApp[k] || 0) + p.len; });
  const byAppRows = Object.keys(byApp).sort((a, b) => byApp[b] - byApp[a]).slice(0, 5)
    .map(k => '<tr><td>' + esc(k) + '</td><td class="mono">' + fmtLen(byApp[k]) + '</td></tr>').join('');
  const byFlow = {};
  PACKETS.forEach(p => { const k = p.dst; byFlow[k] = (byFlow[k] || 0) + p.len; });
  const byFlowRows = Object.keys(byFlow).sort((a, b) => byFlow[b] - byFlow[a]).slice(0, 5)
    .map(k => '<tr><td class="mono">' + esc(k) + '</td><td class="mono">' + fmtLen(byFlow[k]) + '</td></tr>').join('');
  const totalBytes = PACKETS.reduce((s, p) => s + p.len, 0);
  const avgLen = PACKETS.length ? Math.round(totalBytes / PACKETS.length) : 0;
  return '<h4 class="dp-title">数据流量<span class="tag">' + esc(period) + ' 桶</span></h4>'
    + kpiRow([['包', PACKETS.length.toLocaleString('en-US')], ['总字节', fmtSize(totalBytes)], ['峰值桶', max + ' 包'], ['平均包长', avgLen + ' B']])
    + seg([['total','总长度'],['out','发送'],['in','接收']], mode, 'stats-mode')
    + '<div class="dp-row"><label>周期</label><div class="grow">' + seg([['1s','1s'],['5s','5s'],['30s','30s'],['1m','1m']], period, 'stats-period') + '</div></div>'
    + chart
    + '<div class="dp-actions"><button class="btn" data-act="stats-reset">重新统计</button><button class="btn" data-act="stats-off">' + (state.statsOn === false ? '启用统计' : '禁用统计') + '</button></div>'
    + '<div class="dp-sec"><h5>' + (state.statsDim === 'flow' ? '按 IP 和端口统计' : '按进程统计') + '</h5>'
    + seg([['app','按进程'],['flow','按端点']], state.statsDim || 'app', 'stats-dim')
    + '<table class="tiny-table"><thead><tr><th>' + (state.statsDim === 'flow' ? '端点' : '进程') + '</th><th style="width:70px;text-align:right">字节</th></tr></thead><tbody>'
    + (state.statsDim === 'flow' ? byFlowRows : byAppRows) + '</tbody></table></div>'
    + (state.statsOn === false ? '<div class="note-strip">统计已禁用：仅停止采样，抓包不受影响（STA-1001）。</div>' : '');
}

/* —— 面板 4/5/8/10：拦截器 / 修改器 / 回复器 / 重定向 —— */
function panelIntercept(){
  const q = INTERCEPT_QUEUE.filter(x => !x.done);
  return rulePanel('intercept', '拦截器', '规则仅在断点/拦截模式生效；空条件不可启用。', 'intercept', [['待决', q.length]])
    + '<div class="dp-sec"><h5>拦截队列 · ' + q.length + ' 待决</h5>'
    + (q.length ? q.map(x => '<div class="rule"><span class="ridx">#' + x.seq + '</span><span class="rn">' + esc(x.summary) + '</span>'
        + '<button class="icon-xs" data-act="queue-pass" data-id="' + x.id + '" title="放行">' + ic('check', 11) + '</button>'
        + '<button class="icon-xs" data-act="queue-drop" data-id="' + x.id + '" title="丢弃">' + ic('x', 11) + '</button></div>').join('')
      : dpEmpty('stop', '拦截队列为空', '断点开启后命中的请求会出现在这里，可批量放行 / 丢弃 / 改后放行。'))
    + '</div>'
    + '<div class="note-strip">修复参考软件的“全局静默失效”：WebHook 接管时只按域让位，并在此显示接管状态与恢复入口（§26.4.7 / R15）。</div>';
}
function panelModifier(){ return rulePanel('modifier', '修改器', '规则按序号执行；执行仍走 ModificationPlan → 校验 → 修复 → 提交（§13）。', 'modifier'); }
function panelResponder(){ return rulePanel('responder', '回复器', '命中后自动回发；每流每分钟上限 60 次，防回发风暴。', 'responder'); }
function panelRedirect(){ return rulePanel('redirect', '重定向', '原地址支持 * 通配；目标不可达明确失败，不静默回退（RUL-200x）。', 'redirect'); }

/* —— 面板 6：发送器 —— */
function panelComposer(){
  const s = SENDER;
  const items = s.items.length
    ? s.items.map((it, i) => '<div class="rule"><span class="ridx">' + (i + 1) + '</span><span class="rn">' + esc(it.label) + '</span>'
      + '<button class="icon-xs" data-act="sender-del" data-id="' + it.id + '" aria-label="移除">' + ic('x', 11) + '</button></div>').join('')
    : dpEmpty('send', '方案里还没有包', '点「添加当前包」把选中的包加入方案，或「添加明文包」新建一条。');
  return '<h4 class="dp-title">发送器<span class="tag">' + (s.running ? '发送中' : '就绪') + '</span></h4>'
    + kpiRow([['方案包', s.items.length], ['循环', s.count ? s.count + ' 次' : '不限'], ['已发', s.sent], ['失败', s.failed]])
    + seg([['tcp','TCP协议'],['udp','UDP协议'],['ws','WebSocket']], s.proto, 'sender-proto')
    + sec('方案与封包', items + '<div class="dp-row" style="margin-top:4px"><div class="grow"><input class="inp" data-field="sender.scheme" value="' + esc(s.scheme) + '" aria-label="方案名称"></div></div>'
      + '<div class="dp-actions"><button class="btn" data-act="sender-add">添加当前包</button><button class="btn" data-act="sender-add-raw">添加明文包</button><button class="btn" data-act="sender-clear">清空</button>'
      + '<button class="btn" data-act="sender-scheme-import" title="导入发送方案 JSON（整批校验失败不写入）">导入…</button>'
      + '<button class="btn" data-act="sender-scheme-export" title="导出当前方案为 JSON（可回灌导入）">导出…</button></div>')
    + sec('循环与间隔', seg([['list','列表循环'],['one','逐个循环']], s.loop, 'sender-loop')
      + '<div class="dp-row"><label>循环次数</label><div class="grow"><input class="inp" data-field="sender.count" value="' + s.count + '" inputmode="numeric" aria-label="循环次数（0 = 无限制）"></div></div>'
      + '<div class="dp-row"><label>间隔 ms</label><div class="grow"><input class="inp" data-field="sender.iMin" value="' + s.iMin + '" aria-label="最小间隔"></div>'
      + '<span class="dp-hint">–</span><div class="grow"><input class="inp" data-field="sender.iMax" value="' + s.iMax + '" aria-label="最大间隔"></div></div>')
    + '<div class="dp-actions">'
    + '<button class="btn primary" data-act="sender-start" ' + (s.running || !s.items.length ? 'disabled' : '') + '>开始发送</button>'
    + '<button class="btn" data-act="sender-stop" ' + (s.running ? '' : 'disabled') + '>停止</button></div>'
    + (s.status ? '<div class="send-status' + (/^⚠/.test(s.status) ? ' warn' : '') + '">' + esc(s.status) + '</div>' : '')
    + '<p class="dp-hint">已发 ' + s.sent + ' · 失败 ' + s.failed + ' · 发送包追加尾部并标记来源（ModificationStage）。</p>';
}

/* —— 面板 7：HTTP 发送器（v3.21 对齐 src ComposerPanel：次数 / 间隔、停止、查看响应、状态行） —— */
function httpResponseText(r){
  if (!r) return '';
  const lines = [];
  lines.push('目标：' + (r.target || '-'));
  lines.push('状态：' + r.status + ' ' + (r.reason || ''));
  lines.push('正文：' + r.bytes + ' 字节' + (r.truncated ? '（已按上限截断）' : ''));
  lines.push('');
  lines.push('响应头：');
  (r.headers || []).forEach(pair => lines.push('  ' + pair[0] + ': ' + pair[1]));
  lines.push('');
  lines.push('正文预览：');
  lines.push(r.preview || '（无正文）');
  return lines.join('\n');
}
/* 表单校验（与 src ComposerInput.TryBuildHttp / TryParseRepeatAndInterval 同文案） */
function parseHttpInputs(h){
  const method = String(h.method || '').trim().toUpperCase() || 'GET';
  if (method.indexOf(' ') >= 0) return { error:'方法非法：不能包含空格。' };
  const url = String(h.url || '').trim();
  if (!/^[a-zA-Z][a-zA-Z0-9+.-]*:\/\/[^\s]+$/.test(url)) return { error:'URL 非法：需要完整地址，如 http://example.com/path。' };
  const scheme = url.slice(0, url.indexOf('://')).toLowerCase();
  if (scheme !== 'http') return { error:'仅支持明文 http（当前 ' + scheme + '）：未实现 TLS 客户端。' };
  const headerLines = String(h.headers || '').split('\n').map(s => s.trim()).filter(Boolean);
  for (let i = 0; i < headerLines.length; i++){
    if (headerLines[i].indexOf(':') <= 0) return { error:'头非法：' + headerLines[i] + '（需要 Name: Value）。' };
  }
  const repeatText = String(h.count == null ? '' : h.count).trim();
  let repeat = 1;
  if (repeatText && !/^-?\d+$/.test(repeatText)) return { error:'次数非法：' + repeatText + '（需要整数）。' };
  if (repeatText) repeat = Number(repeatText);
  if (repeat < 1 || repeat > 1000) return { error:'次数非法：' + repeat + '（应在 1–1000）。' };
  const intervalText = String(h.intervalMs == null ? '' : h.intervalMs).trim();
  let intervalMs = 0;
  if (intervalText && !/^-?\d+$/.test(intervalText)) return { error:'间隔非法：' + intervalText + '（需要整数毫秒）。' };
  if (intervalText) intervalMs = Number(intervalText);
  if (intervalMs < 0 || intervalMs > 600000) return { error:'间隔非法：' + intervalMs + '（应在 0–600000 毫秒）。' };
  return { method, url, host:url.slice(7).split('/')[0], repeat, intervalMs };
}
function panelHttp(){
  const h = HTTP_SENDER;
  const p = h.progress;
  const tag = h.running ? ('发送中' + (p ? ' ' + p.i + '/' + p.n : '')) : '就绪';
  const last = h.last;
  const status = h.status || '填好请求后点「发送」（明文 http，按 Host 解析目标）。';
  const host = (String(h.url || '').match(/^[a-zA-Z][a-zA-Z0-9+.-]*:\/\/([^/?#]+)/) || [])[1] || '—';
  const cnt = (h.count == null || h.count === '') ? 1 : h.count;
  const gap = (h.intervalMs == null || h.intervalMs === '') ? 0 : h.intervalMs;
  /* v3.26：表单实时校验（与 http-send 共用 parseHttpInputs 同一套规则与文案）：非法时标红并禁用发送 */
  const chk = parseHttpInputs(h);
  const bad = chk.error || '';
  const checkLine = bad
    ? '<div class="send-status warn" data-role="http-check">⚠ ' + esc(bad) + '</div>'
    : '<div class="send-status ok" data-role="http-check">✓ 校验通过：' + esc(chk.method + ' ' + chk.url
        + (chk.repeat > 1 ? ' · 发送 ' + chk.repeat + ' 次 · 间隔 ' + chk.intervalMs + ' ms' : '')) + '</div>';
  return '<h4 class="dp-title">HTTP 发送器<span class="tag">' + tag + '</span></h4>'
    + kpiRow([['方法', h.method], ['目标', host], ['次数', cnt], ['间隔', gap + ' ms']])
    + '<p class="dp-hint">按 ReplayService 以明文 http 新建连接发送（无 TLS 客户端、https 请走代理抓包）；可循环多次，收到回包后可「查看响应」。</p>'
    + '<div class="dp-row"><label>方法</label><div class="grow"><select class="inp" data-field="http.method" aria-label="方法">'
    + ['GET','POST','PUT','DELETE'].map(m => '<option ' + (h.method === m ? 'selected' : '') + '>' + m + '</option>').join('') + '</select></div></div>'
    + '<div class="dp-row"><label>URL</label><div class="grow"><input class="inp" data-field="http.url" value="' + esc(h.url) + '" aria-label="URL"></div></div>'
    + '<div class="dp-row"><label>次数</label><div class="grow"><input class="inp" data-field="http.count" value="' + esc(String(h.count == null ? '' : h.count)) + '" inputmode="numeric" placeholder="1–1000，缺省 1" aria-label="发送次数"></div></div>'
    + '<div class="dp-row"><label>间隔 ms</label><div class="grow"><input class="inp" data-field="http.intervalMs" value="' + esc(String(h.intervalMs == null ? '' : h.intervalMs)) + '" inputmode="numeric" placeholder="0–600000，缺省 0" aria-label="发送间隔（毫秒）"></div></div>'
    + sec('请求头', '<textarea class="inp" data-field="http.headers" aria-label="请求头">' + esc(h.headers) + '</textarea>')
    + sec('请求体', '<textarea class="inp" data-field="http.body" aria-label="请求体">' + esc(h.body) + '</textarea>')
    + checkLine
    + '<div class="dp-actions"><button class="btn primary" data-act="http-send" ' + (h.running || bad ? 'disabled' : '') + '>发送</button>'
    + '<button class="btn" data-act="http-stop" ' + (h.running ? '' : 'disabled') + '>停止</button>'
    + '<button class="btn" data-act="http-response" ' + (last && !h.running ? '' : 'disabled') + ' title="' + (last ? '查看最近一次响应（状态行 / 响应头 / 正文预览）' : '还没有可查看的响应：先点「发送」并成功收到回包') + '">查看响应</button>'
    + '<button class="btn" data-act="http-clear" title="清空表单（不影响已保存的响应）">清空</button>'
    + '<button class="btn" data-act="http-add">加入方案</button></div>'
    + '<div class="send-status' + (/^⚠/.test(status) ? ' warn' : '') + '">' + esc(status) + '</div>'
    + (last
      ? '<div class="tool-out">' + esc('目标：' + last.target + '\n状态：' + last.status + ' ' + last.reason + '\n正文：' + last.bytes + ' 字节' + (last.truncated ? '（已截断）' : '') + '\n正文预览：' + (last.preview || '（无正文）')) + '</div>'
      : '<p class="dp-hint">非幂等方法不自动重试；响应可回抓关联（RecaptureCorrelationService）。</p>');
}

/* —— 面板 9：取值器 —— */
function evalValue(v){
  if (v.kind === 'simple') return v.src;
  if (v.kind === 'packet') return v.result;
  const map = {}; VALUES.forEach(x => { const n = Number(x.result); if (!isNaN(n)) map[x.name] = n; });
  let expr = v.src.replace(/\{([^}]+)\}/g, (m, k) => (map[k] !== undefined ? map[k] : '0'));
  if (!/^[\d\s+\-*/().]+$/.test(expr)) return '表达式非法（仅数字与 + - * /）';
  try { const r = Function('"use strict";return (' + expr + ')')(); return String(r); } catch (e) { return '求值失败'; }
}
/* v3.25：取值器 = 左清单（多选一）+ 右主体（选中项的来源 / 结果 / 求值与操作） */
function valueKindLabel(kind){ return kind === 'simple' ? '直接值' : kind === 'packet' ? '包提取' : '表达式'; }
function valueKindBadge(kind){ return kind === 'simple' ? '值' : kind === 'packet' ? '包' : '式'; }
function valuesSelected(){
  return VALUES.find(v => v.id === state.valueSel) || VALUES[0] || null;
}
function panelValues(){
  const cur = valuesSelected();
  /* v3.26：左清单支持过滤（名称 / 种类 / 类型 / 结果）；空清单与无匹配分别给空状态 */
  const q = dpQueryOf('values');
  const list = VALUES.filter(v => dpFilterHit('values', v.name + ' ' + valueKindLabel(v.kind) + ' ' + v.type + ' ' + v.result));
  const side = '<h5 class="dp-sub">取值清单<span class="dp-count">' + dpCountText('values', list.length, VALUES.length) + '</span></h5>'
    + dpFilter('values', '过滤：名称 / 类型 / 结果')
    + '<div class="dp-list" data-scroll="valueslist">'
    + (VALUES.length
      ? (list.length
          ? list.map(v => dpItem(!!(cur && v.id === cur.id), 'value-pick', v.id, v.name,
              valueKindLabel(v.kind) + ' · ' + v.type + ' · ' + v.result)).join('')
          : dpEmpty('search', '没有匹配的取值项', '当前过滤「' + q + '」无命中；换个关键词或清除过滤。',
              '<button class="btn" data-act="panel-filter-clear" data-panel="values">清除过滤</button>'))
      : dpEmpty('apps', '还没有取值项', '取值项来自包字段或表达式；表达式只允许数字与 + - * / 与 {引用}。',
          '<button class="btn primary" data-act="value-add">添加表达式</button>'))
    + '</div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="value-add">添加表达式</button>'
    + '<button class="btn" data-act="value-io">导入/导出</button></div>';
  const main = cur
    ? '<h5 class="dp-sub">' + esc(cur.name) + '<span class="dp-count">' + valueKindBadge(cur.kind) + '</span></h5>'
      + kpiRow([['当前结果', cur.result], ['类型', cur.type], ['来源', valueKindLabel(cur.kind)],
          ['清单', VALUES.length + ' 项']])
      + '<div class="dp-card"><b>' + esc(cur.name) + '</b>'
      + '<span class="mono">' + (cur.kind === 'expr' ? '表达式：' + esc(cur.src) : '来源：' + esc(cur.src)) + '</span>'
      + '<span class="dp-hint">' + esc(cur.kind === 'expr'
          ? '求值规则：仅数字与 + - * / 与 {引用}；保存时检测循环引用，单次求值步数上限 10k。'
          : cur.kind === 'packet'
            ? '从包字节按偏移与长度提取；包不在当前会话时保留上次结果并标注来源。'
            : '直接值：不随会话变化，仅参与表达式引用。') + '</span></div>'
      + '<div class="dp-actions"><button class="btn primary" data-act="value-eval" data-id="' + cur.id + '">重新求值</button>'
      + '<button class="btn" data-act="value-del" data-id="' + cur.id + '">删除</button>'
      + '<button class="btn" data-act="copy-panel-text" data-name="取值器">复制面板文本</button></div>'
      + '<div class="note-strip">白名单表达式：仅数字与 + - * / 与 {引用}；保存时检测循环引用，单次求值步数上限 10k；求值失败显示原因而不抛出。</div>'
    : '<p class="dp-hint">在左侧选择或添加一个取值项。</p>';
  return '<h4 class="dp-title">取值器<span class="tag">' + VALUES.length + ' 个值</span></h4>' + dpCols(side, main);
}

/* —— 面板 11：封包比对 —— */
function panelCompare(){
  const c = COMPARE;
  const tok = s => String(s || '').trim() ? String(s).trim().split(/\s+/).length : 0;
  const shown = c.hideSame ? c.rows.filter(r => !r.same).length : c.rows.length;
  const kpis = c.done
    ? [['差异', c.diff], ['相同', Math.max(0, c.rows.length - c.diff)], ['行', c.rows.length], ['显示', shown]]
    : [['左侧', tok(c.left) + ' 字节'], ['右侧', tok(c.right) + ' 字节'], ['状态', '待比对']];
  let body = kpiRow(kpis) + '<p class="dp-hint">左右最多各 64KB，超限截断提示（CMP-2001）；隐藏无差异行只显示差异块。</p>'
    + '<div class="cmp"><textarea class="inp" data-field="compare.left" aria-label="左侧数据">' + esc(c.left) + '</textarea>'
    + '<textarea class="inp" data-field="compare.right" aria-label="右侧数据">' + esc(c.right) + '</textarea></div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="compare-run">比对</button>'
    + '<button class="btn" data-act="compare-hide">' + (c.hideSame ? '显示全部行' : '隐藏无差异行') + '</button>'
    + '<button class="btn" data-act="compare-swap">交换左右</button></div>';
  if (c.done){
    const rows = c.rows.filter(r => !c.hideSame || !r.same);
    body += '<div class="dp-sec"><h5>差异 ' + c.diff + ' 处 · 显示 ' + rows.length + ' 行</h5>'
      + '<table class="tiny-table"><thead><tr><th style="width:26px">#</th><th>左</th><th>右</th></tr></thead><tbody>'
      + rows.slice(0, 40).map(r => '<tr style="' + (r.same ? '' : 'background:var(--st-hi-bg)') + '"><td class="mono">' + r.i + '</td><td class="mono">' + esc(r.a) + '</td><td class="mono">' + esc(r.b) + '</td></tr>').join('')
      + '</tbody></table></div>';
  }
  return '<h4 class="dp-title">封包比对<span class="tag">字节 diff</span></h4>' + body;
}

/* —— 面板 12：工具箱 · 通用组（9 页签；纯本地；与协议无关） —— */
const TOOL_TABS = [['enc','编码转换'],['radix','进制转换'],['zip','压缩解压'],['crypto','加密解密'],['ts','时间戳'],['regex','正则'],['pwd','随机密码'],['find','内容搜索'],['extract','内容提取']];
function toolboxGeneral(){
  const t = TOOL;
  const head = '<div class="toolgrid">' + TOOL_TABS.map(([k, label]) =>
      '<button class="tool-tab ' + (t.tab === k ? 'on' : '') + '" data-act="tool-tab" data-value="' + k + '">' + esc(label) + '</button>').join('') + '</div>';
  let body = '';
  if (t.tab === 'enc'){
    body = '<textarea class="inp" data-field="tool.input" aria-label="输入">' + esc(t.input) + '</textarea>'
      + '<div class="dp-actions"><button class="btn primary" data-act="tool-run">转换</button>'
      + '<label class="chk"><input type="checkbox" data-field="tool.upper" ' + (t.upper ? 'checked' : '') + '>Hex 大写</label>'
      + '<button class="btn" data-act="tool-copy">复制结果</button></div>'
      + '<div class="tool-out">' + esc(t.out || '转换结果：ASCII / UTF-8 / GB18030 / Unicode / URL / Base64 / Hex') + '</div>';
  } else if (t.tab === 'radix'){
    body = '<div class="dp-row"><label>输入</label><div class="grow"><input class="inp" data-field="tool.radix" value="' + esc(t.radix) + '" aria-label="进制输入"></div></div>'
      + '<div class="dp-actions"><button class="btn primary" data-act="radix-run">转换</button></div>'
      + '<div class="tool-out">' + esc(t.radixOut || '2 / 8 / 10 / 16 进制互转（大整数用字符串算法）') + '</div>';
  } else if (t.tab === 'zip'){
    body = '<p class="dp-hint">GZip / Brotli / Deflate 压缩与解压；解压体积上限 64MB（防解压炸弹）。</p>'
      + '<textarea class="inp" data-field="tool.input" aria-label="压缩输入">' + esc(t.input) + '</textarea>'
      + '<div class="dp-actions"><button class="btn" data-act="tool-zip">压缩</button><button class="btn" data-act="tool-unzip">解压</button></div>'
      + '<div class="note-strip">原型不执行真实压缩流（避免阻塞 UI）；正式实现经 CompressionTool + 上限校验，超限中止（TLB-200x）。</div>';
  } else if (t.tab === 'crypto'){
    body = '<p class="dp-hint">AES-GCM / AES-CBC / DES（仅兼容测试）/ RC4（仅解码展示）。密钥不落盘、不进日志。</p>'
      + '<textarea class="inp" data-field="tool.input" aria-label="待处理文本">' + esc(t.input) + '</textarea>'
      + '<div class="dp-actions"><button class="btn primary" data-act="tool-base64">Base64 编码</button><button class="btn" data-act="tool-base64d">Base64 解码</button></div>'
      + '<div class="note-strip">原型仅提供 Base64 往返示例；加密原语由 BCL 在模块内执行（TLB-1001）。</div>';
  } else if (t.tab === 'ts'){
    body = '<div class="dp-row"><label>时间</label><div class="grow"><input class="inp" data-field="tool.ts" value="' + esc(t.ts) + '" aria-label="时间"></div></div>'
      + '<div class="dp-actions"><button class="btn primary" data-act="ts-run">转换</button></div>'
      + '<div class="tool-out">' + esc(t.tsOut || 'Unix 秒 / 毫秒 ↔ 本地 / UTC') + '</div>';
  } else if (t.tab === 'regex'){
    body = '<div class="dp-row"><label>表达式</label><div class="grow"><input class="inp" data-field="tool.regex" value="' + esc(t.regex) + '" aria-label="正则"></div></div>'
      + '<textarea class="inp" data-field="tool.regexText" aria-label="测试文本">' + esc(t.regexText) + '</textarea>'
      + '<div class="dp-actions"><button class="btn primary" data-act="regex-run">匹配</button></div>'
      + '<div class="tool-out">' + esc(t.regexOut || '匹配 0 处（500ms 超时中止）') + '</div>';
  } else if (t.tab === 'pwd'){
    body = '<div class="dp-row"><label>长度</label><div class="grow"><input class="inp" data-field="tool.pwdLen" value="' + t.pwdLen + '" aria-label="长度"></div></div>'
      + '<div class="dp-actions"><button class="btn primary" data-act="pwd-run">生成</button><button class="btn" data-act="tool-copy">复制</button></div>'
      + '<div class="tool-out">' + esc(t.pwd || '使用 RandomNumberGenerator 生成，排除易混淆字符') + '</div>';
  } else if (t.tab === 'find'){
    body = '<div class="dp-row"><label>关键词</label><div class="grow"><input class="inp" data-field="tool.keyword" value="' + esc(t.keyword) + '" aria-label="关键词"></div></div>'
      + '<textarea class="inp" data-field="tool.input" aria-label="待搜索文本">' + esc(t.input) + '</textarea>'
      + '<div class="dp-actions"><button class="btn primary" data-act="find-run">搜索</button></div>'
      + '<div class="tool-out">' + esc(t.findOut || '只读、分块扫描；不缓存文件内容') + '</div>';
  } else {
    body = '<div class="dp-row"><label>关键词</label><div class="grow"><input class="inp" data-field="tool.keyword" value="' + esc(t.keyword) + '" aria-label="关键词"></div></div>'
      + '<textarea class="inp" data-field="tool.extract" aria-label="待提取文本">' + esc(t.extract) + '</textarea>'
      + '<div class="dp-actions"><button class="btn primary" data-act="extract-run">提取</button></div>'
      + '<div class="tool-out">' + esc(t.findOut || '按关键词提取片段（前后 12 字符）') + '</div>';
  }
  return head + body;
}

/* v3.2：工具箱外层——协议上下文 + 组切换（通用 / 各协议族），工具随协议变化（§28.2） */
function panelToolbox(){
  const fam = curProtoFamily();
  const famDef = FAMILY_BY_ID[fam] || FAMILY_BY_ID.custom;
  const g = state.toolGroup || 'general';
  const n = (PROTO_TOOLSETS[fam] || []).length;
  const grpLabel = g === 'general' ? '通用' : ((FAMILY_BY_ID[g] || {}).name || g);
  const ctx = PROTO_FAMILIES.map(f => '<button class="pctx ' + (fam === f.id ? 'on' : '') + '" data-act="proto-focus" data-value="' + f.id + '" title="' + esc(f.chips.join(' / ')) + '">' + esc(f.name) + '</button>').join('');
  const head = '<h4 class="dp-title">工具箱<span class="tag">按协议自适应</span></h4>'
    + kpiRow([['当前协议', (curPkt() || {}).proto || '—'], ['协议族', famDef.name], ['协议工具', n], ['当前组', grpLabel]])
    + '<p class="dp-hint">当前协议：<b>' + esc(famDef.name) + '</b>（' + esc((curPkt() || {}).proto || '—') + '）· 选中包变化会自动切换；点击协议族可锁定。'
    + '「通用」组保留与协议无关的编码/进制/压缩等工具。</p>'
    + '<div class="proto-ctx">' + ctx + '</div>'
    + '<div class="toolgrid">'
    + '<button class="tool-tab ' + (g === 'general' ? 'on' : '') + '" data-act="tool-group" data-value="general">通用</button>'
    + PROTO_FAMILIES.map(f => '<button class="tool-tab ' + (g === f.id ? 'on' : '') + '" data-act="tool-group" data-value="' + f.id + '">' + esc(f.name) + '</button>').join('')
    + '</div>';
  if (g === 'general'){
    /* 默认停在「通用」组；给一个一步跳到当前协议工具的入口，免得用户以为工具箱只有编解码 */
    return head + (n ? '<div class="dp-actions"><button class="btn primary" data-act="tool-group" data-value="' + fam + '">切到'
      + esc(famDef.name) + '工具（' + n + ' 个）</button></div>' : '') + toolboxGeneral();
  }
  return head + protoToolset(g);
}
function protoToolset(g){
  const list = PROTO_TOOLSETS[g] || [];
  const cur = list.find(t => t.id === state.protoTool) || list[0];
  if (!cur) return '<p class="dp-hint">该协议族暂无专用工具。</p>';
  const tabs = list.map(t => '<button class="pctx ' + (cur.id === t.id ? 'on' : '') + '" data-act="proto-tool" data-value="' + t.id + '">' + esc(t.name) + '</button>').join('');
  return '<div class="tool-grp">' + tabs + '</div>'
    + '<p class="toolset-hint">' + esc(cur.hint) + '</p>'
    + '<textarea class="inp" data-field="tool.input" aria-label="工具输入">' + esc(TOOL.input) + '</textarea>'
    + '<div class="dp-actions"><button class="btn primary" data-act="proto-tool-run" data-tool="' + cur.id + '">执行</button>'
    + '<button class="btn" data-act="proto-tool-fill" data-tool="' + cur.id + '">带入当前包</button>'
    + '<button class="btn" data-act="proto-tool-copy">复制结果</button></div>'
    + '<div class="tool-out">' + esc(state.protoToolOut || '输出：' + cur.name + '（本地执行，不上传，不发起网络请求）') + '</div>'
    + '<p class="dp-hint">执行结果只读；「带入当前包」取选中包的端口 / URL / 报文 Hex，取不到时给可运行的最小样例。</p>';
}

/* —— 面板 13：日志 —— */
function panelLog(){
  const lv = state.logLevel || 'all';
  const q = (state.logQuery || '').trim().toLowerCase();
  const rows = state.logCleared ? [] : LOGS.filter(l => (lv === 'all' || l[1] === lv) && (!q || (l[2] + ' ' + l[3]).toLowerCase().includes(q)));
  const warnN = LOGS.filter(l => l[1] === 'W').length, errN = LOGS.filter(l => l[1] === 'E').length;
  return '<h4 class="dp-title">日志<span class="tag">' + rows.length + ' / ' + LOGS.length + '</span></h4>'
    + kpiRow([['显示', rows.length], ['总计', LOGS.length], ['警告', warnN], ['错误', errN]])
    + seg([['all','全部'],['I','Info'],['W','Warn'],['E','Error']], lv, 'log-level')
    + '<input class="inp" data-field="logQuery" value="' + esc(state.logQuery || '') + '" placeholder="搜索来源 / 内容（默认脱敏）" aria-label="搜索日志">'
    + '<div class="logbox" data-scroll="log">' + (rows.length ? rows.map(l =>
        '<div class="lv-' + l[1] + '">' + l[0] + ' ' + l[1] + ' ' + l[2] + '  ' + esc(l[3]) + '</div>').join('') : '<div>' + (state.logCleared ? '视图已清空（日志文件未删除）' : '无匹配日志') + '</div>') + '</div>'
    + '<div class="dp-actions"><button class="btn" data-act="log-clear">' + (state.logCleared ? '恢复视图' : '清空视图') + '</button><button class="btn" data-act="log-export">导出诊断包</button></div>'
    + '<p class="dp-hint">面板只读；清空仅清视图，不删日志文件。导出不含载荷与 token。</p>';
}

/* —— 面板 14/15/16/17：MCP / API / WebHook / 转发器 —— */
function panelMcp(){
  const on = !!state.services.mcp;
  return '<h4 class="dp-title">AI-MCP<span class="tag">' + (on ? '运行中' : '已停止') + '</span></h4>'
    + kpiRow([['服务', on ? '运行中' : '已停止'], ['端口', MCP_CFG.port], ['协议', 'JSON-RPC']])
    + '<p class="dp-hint">JSON-RPC 本地服务，供 AI 客户端调用抓包/发送/过滤工具（复用 NetLens.Mcp）。</p>'
    + '<div class="dp-row"><label>端口</label><div class="grow"><input class="inp" data-field="mcp.port" value="' + MCP_CFG.port + '" aria-label="MCP 端口"></div></div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="svc-toggle" data-svc="mcp">' + (on ? '停止服务' : '启动服务') + '</button>'
    + '<button class="btn" data-act="mcp-copy">复制 mcp.json</button></div>'
    + '<div class="tool-out">' + esc('{\n  "mcpServers": {\n    "netlens": { "url": "http://127.0.0.1:' + MCP_CFG.port + '/mcp" }\n  }\n}') + '</div>'
    + '<p class="dp-hint">只展示/复制配置，不自动改用户 IDE 配置。</p>';
}
function panelApi(){
  const on = !!state.services.api;
  const ep = [['POST','/api/send','发送指定包'],['POST','/api/target/clear','清空目标'],['GET','/api/target/list','目标列表'],['GET','/api/packet/count','包计数'],['GET','/api/packet/list','包列表（分页 ≤200）'],['GET','/api/packet/get','包详情']];
  return '<h4 class="dp-title">本地 API<span class="tag">' + (on ? '监听 ' + API_CFG.port : '已停止') + '</span></h4>'
    + kpiRow([['服务', on ? '监听中' : '已停止'], ['端口', API_CFG.port], ['端点', ep.length], ['仅回环', API_CFG.loopback ? '是' : '否']])
    + '<div class="dp-row"><label>端口</label><div class="grow"><input class="inp" data-field="api.port" value="' + API_CFG.port + '" aria-label="API 端口"></div></div>'
    + '<label class="chk"><input type="checkbox" data-field="api.loopback" ' + (API_CFG.loopback ? 'checked' : '') + '>仅回环地址（127.0.0.1）</label>'
    + '<div class="dp-row"><label>Token</label><div class="grow dp-hint">' + (API_CFG.hasToken ? '已生成（仅存 ISecretStore，不回显）' : '未生成') + '</div>'
    + '<button class="btn" data-act="api-token">' + (API_CFG.hasToken ? '重置' : '生成') + '</button></div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="svc-toggle" data-svc="api">' + (on ? '停止服务' : '启动服务') + '</button></div>'
    + '<table class="tiny-table"><thead><tr><th style="width:38px">方法</th><th>端点</th></tr></thead><tbody>'
    + ep.map(e => '<tr><td class="mono">' + e[0] + '</td><td class="mono" title="' + e[2] + '">' + e[1] + '</td></tr>').join('') + '</tbody></table>'
    + '<p class="dp-hint">响应统一 { code, message, data }；默认关闭、默认仅回环；开启需 token + 限流（API-200x）。</p>';
}
function panelWebhook(){
  const on = !!state.services.webhook;
  const w = WEBHOOK_CFG;
  const scope = [w.req ? '请求域' : '', w.res ? '响应域' : ''].filter(Boolean).join(' + ') || '未勾选';
  const host = (String(w.url || '').match(/^[a-z]+:\/\/([^/?#]+)/i) || [])[1] || '—';
  return '<h4 class="dp-title">WebHook<span class="tag">' + (on ? '运行中' : '已停止') + '</span></h4>'
    + kpiRow([['服务', on ? '运行中' : '已停止'], ['接管域', on ? scope : '内置规则生效'], ['回调', host]])
    + '<div class="dp-row"><label>接口地址</label><div class="grow"><input class="inp" data-field="webhook.url" value="' + esc(w.url) + '" aria-label="WebHook 地址"></div></div>'
    + '<div class="dp-sec first"><h5>接管域（接管后内置规则在该域让位）</h5>'
    + '<label class="chk"><input type="checkbox" data-field="webhook.req" ' + (w.req ? 'checked' : '') + '>请求域</label>'
    + '<label class="chk"><input type="checkbox" data-field="webhook.res" ' + (w.res ? 'checked' : '') + '>响应域</label></div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="svc-toggle" data-svc="webhook">' + (on ? '停止服务' : '启动服务') + '</button>'
    + '<button class="btn" data-act="webhook-test">测试回调</button>'
    + '<button class="btn" data-act="webhook-restore">恢复内置规则</button></div>'
    + '<div class="note-strip">' + (on ? 'WebHook 已接管：' + (w.req ? '请求域 ' : '') + (w.res ? '响应域 ' : '') + '→ 拦截/修改/回复/取值规则在这些域暂不生效。'
        : '内置规则生效中。开启后仅接管勾选域，可一键恢复（AutomationGate）。') + '</div>';
}
function panelForwarder(){
  const on = !!state.services.forwarder;
  return '<h4 class="dp-title">转发器<span class="tag">' + (on ? '转发中' : '已停止') + '</span></h4>'
    + kpiRow([['服务', on ? '转发中' : '已停止'], ['并发', FWD_CFG.conc], ['队列', FWD_CFG.queue], ['丢弃', FWD_CFG.dropped]])
    + '<div class="dp-row"><label>并发数</label><div class="grow"><input class="inp" data-field="fwd.conc" value="' + FWD_CFG.conc + '" aria-label="并发数"></div>'
    + '<label style="min-width:auto">队列</label><div class="grow"><input class="inp" data-field="fwd.queue" value="' + FWD_CFG.queue + '" aria-label="队列上限"></div></div>'
    + '<div class="dp-row"><label>目标地址</label><div class="grow"><input class="inp" data-field="fwd.target" value="' + esc(FWD_CFG.target) + '" aria-label="转发目标"></div></div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="svc-toggle" data-svc="forwarder">' + (on ? '停止转发' : '启用转发') + '</button>'
    + '<button class="btn" data-act="fwd-test">测试转发</button></div>'
    + '<div class="dp-sec"><h5>转发规则</h5>' + ruleList('forwarder') + '</div>'
    + '<p class="dp-hint">有界队列；队满丢弃并计数（当前丢弃 ' + FWD_CFG.dropped + '）。转发不阻塞抓包管线。</p>';
}

/* —— 面板 18：解码器（v3.25：左清单选解码器、右主体测试区） —— */
function panelDecoder(){
  const d = DECODERS.find(x => x.id === DEC_TEST.id) || DECODERS[0];
  const typeN = {};
  DECODERS.forEach(x => { typeN[x.type] = 1; });
  /* v3.26：左清单支持按名称 / 类型 / 描述过滤；无匹配给空状态与清除过滤 */
  const q = dpQueryOf('decoder');
  const list = DECODERS.filter(x => dpFilterHit('decoder', x.name + ' ' + x.type + ' ' + x.ver + ' ' + x.desc));
  const side = '<h5 class="dp-sub">解码器清单<span class="dp-count">' + dpCountText('decoder', list.length, DECODERS.length) + '</span></h5>'
    + dpFilter('decoder', '过滤：名称 / 类型')
    + '<div class="dp-list" data-scroll="declist">' + (list.length
      ? list.map(x => dpItem(!!(d && x.id === d.id), 'decoder-pick', x.id, x.name, x.type + ' · v' + x.ver)).join('')
      : dpEmpty('search', '没有匹配的解码器', '当前过滤「' + q + '」无命中；换个关键词或清除过滤。',
          '<button class="btn" data-act="panel-filter-clear" data-panel="decoder">清除过滤</button>')) + '</div>'
    + '<div class="note-strip">解码器只作用于显示副本，不改原包；密钥 / 模式存插件配置，不进日志。</div>';
  const main = d
    ? '<h5 class="dp-sub">测试区 · ' + esc(d.name) + '<span class="dp-count">v' + esc(d.ver) + '</span></h5>'
      + kpiRow([['当前', d.name], ['类型', d.type], ['版本', d.ver], ['类别', Object.keys(typeN).length + ' 类']])
      + '<div class="dp-card"><b>' + esc(d.name) + ' · ' + esc(d.type) + '</b>'
      + '<span class="dp-hint">' + esc(d.desc) + '</span></div>'
      + '<textarea class="inp" data-field="decTest.input" aria-label="测试输入">' + esc(DEC_TEST.input) + '</textarea>'
      + '<div class="dp-actions"><button class="btn primary" data-act="decoder-run" data-dir="decode">解码 &gt;&gt;</button>'
      + '<button class="btn" data-act="decoder-run" data-dir="encode">&lt;&lt; 编码</button></div>'
      + '<div class="tool-out">' + esc(DEC_TEST.out || '测试区只处理输入，不触碰真实流量') + '</div>'
      + '<p class="dp-hint">失败显示原因不抛异常；测试区只处理输入，不触碰真实流量。</p>'
    : '<p class="dp-hint">暂无解码器。</p>';
  return '<h4 class="dp-title">解码器管理<span class="tag">' + DECODERS.length + ' 个</span></h4>' + dpCols(side, main);
}

/* —— 面板 19：桌面（主页） —— */
function panelHome(){
  const recent = [['2026-12-18 21:04','会话 · Chrome/微信', '1,284 包'],['2026-12-18 09:12','回归 · 钉钉 RPC','640 包'],['2026-12-17 18:40','代理 · MITM 调试','3,102 包']];
  return '<h4 class="dp-title">桌面<span class="tag">本地记录</span></h4>'
    + '<p class="dp-hint">无捕获时的入口：近期会话、导入、帮助与快捷键。不内嵌网络内容。</p>'
    + '<div class="dp-sec">' + recent.map(r => '<div class="rule"><span class="ridx">' + r[0] + '</span><span class="rn">' + esc(r[1]) + '</span><span class="ridx">' + r[2] + '</span></div>').join('') + '</div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="import-file">导入 pcap</button><button class="btn" data-act="import-file">导入 HAR</button><button class="btn" data-act="import-file">导入 SAZ</button></div>'
    + '<div class="dp-sec"><h5>快捷键</h5><p class="dp-hint">F5 启动 · F6 停止 · F7 重新开始 · F8 发送 · F9 停止发送 · F4 捕获配置 · Ctrl+K 过滤 · Ctrl+Shift+B 字节视图</p></div>';
}

/* =========================================================================
 * v3.24：面板内容增强（规范 §26.3.2）—— 承载面为弹窗的 5 个内容型面板
 *   follow   追踪流：左选流、右看重组成内容（方向 / 时间 / 字节 / 载荷）+ 流级指标
 *   editpkt  编辑封包：定长字段与载荷可改，校验状态实时反馈，校验通过才可发送
 *   replay   批量重放：左选方案、右看参数与包清单，可开始 / 停止
 *   mockserver Mock 服务器：服务开关 + 规则表（启停 / 删除 / 新增 / 命中计数）
 *   codegen  代码生成：左选来源请求、右按语言生成代码块，可复制 / 去发送
 * 全部复用 renderPanelBody 的内容入口，不另起一套弹窗内容；数据来自 panel-data.js。
 * ========================================================================= */

/* —— v3.24：追踪流（弹窗）—— */
function followFlows(){
  /* 流 = 同一 5 元组的包序列（nicFlows 聚合）；优先展示多包流，会话里全是单包流时退回全部 */
  const all = nicFlows(PACKETS);
  const multi = all.filter(f => f.packets > 1).sort((a, b) => b.bytes - a.bytes);
  return (multi.length ? multi : all.slice().sort((a, b) => b.bytes - a.bytes)).slice(0, 12);
}
function followFlowOf(){
  const flows = followFlows();
  if (!flows.length) return null;
  return flows.find(f => f.key === state.followFlow) || flows[0];
}
/* 单包的重组载荷预览：能拿到方法 / URL 时按 HTTP 请求行显示；否则明确标注只显示元数据（不伪造明文） */
function followMsg(p){
  const dir = p.dir === 'in' ? 'in' : 'out';
  const payload = (p.method && p.method !== '—')
    ? p.method + ' ' + p.url + '  [' + p.proto + ']'
    : p.proto + ' · ' + (p.url || (p.src + ' → ' + p.dst)) + '（' + p.len + ' 字节；未解出应用层明文，只显示元数据）';
  return { dir:dir, seq:p.seq, time:p.time, len:p.len, payload:payload };
}
function followText(flow, pkts){
  return ['追踪流 ' + flow.key,
    '协议 ' + flow.proto + (flow.domains.length ? ' · 域名 ' + flow.domains.join(', ') : ''),
    '包 ' + flow.packets + ' · 字节 ' + fmtSize(flow.bytes) + ' · 时长 ' + flow.duration, '']
    .concat(pkts.map(p => { const m = followMsg(p);
      return (m.dir === 'in' ? '← ' : '→ ') + '#' + m.seq + ' ' + m.time + ' ' + m.len + ' B  ' + m.payload; })).join('\n');
}
function panelFollow(){
  const flows = followFlows();
  const flow = followFlowOf();
  if (!flow) return '<h4 class="dp-title">追踪流<span class="tag">只读重组</span></h4>'
    + dpEmpty('send', '当前会话还没有包', '先开始采集，或在列表中选择一条 TCP/UDP 会话，这里按流重组展示双向消息。',
        '<button class="btn primary" data-act="capture-start">开始抓包</button>');
  const pkts = PACKETS.filter(p => flow.seqs.indexOf(p.seq) >= 0);
  const outN = pkts.filter(p => p.dir !== 'in').length, inN = pkts.length - outN;
  /* v3.26：流列表支持按域名 / IP / 协议过滤；无匹配给空状态与清除过滤 */
  const q = dpQueryOf('follow');
  const shown = flows.filter(f => dpFilterHit('follow', f.key + ' ' + f.proto + ' ' + f.domains.join(' ') + ' ' + f.ip1 + ' ' + f.ip2));
  const side = '<h5 class="dp-sub">流列表<span class="dp-count">' + dpCountText('follow', shown.length, flows.length) + '</span></h5>'
    + dpFilter('follow', '过滤：域名 / IP / 协议')
    + '<div class="dp-list" data-scroll="followflow">' + (shown.length
      ? shown.map(f => dpItem(f.key === flow.key, 'follow-pick', f.key, f.domains[0] || (f.ip1 + ' ↔ ' + f.ip2),
          f.proto + ' · ' + f.packets + ' 包 · ' + fmtSize(f.bytes))).join('')
      : dpEmpty('search', '没有匹配的流', '当前过滤「' + q + '」无命中；换个关键词或清除过滤。',
          '<button class="btn" data-act="panel-filter-clear" data-panel="follow">清除过滤</button>')) + '</div>';
  const main = '<div class="flow-head"><b>' + esc(flow.key.split('|').slice(1).join(' ↔ ')) + '</b>'
    + '<span class="tag">' + esc(flow.proto) + '</span>'
    + (flow.domains.length ? '<span class="dp-hint">' + esc(flow.domains.join(' · ')) + '</span>' : '') + '</div>'
    + kpiRow([['包', flow.packets], ['字节', fmtSize(flow.bytes)], ['方向', outN + '→ · ' + inN + '←'], ['时长', flow.duration]])
    + '<div class="flow-list" data-scroll="followmsgs">' + pkts.map(p => {
      const m = followMsg(p);
      return '<div class="flow-msg ' + m.dir + '"><div class="fm-meta"><span>' + (m.dir === 'in' ? '← 入' : '→ 出') + ' · #' + m.seq + '</span>'
        + '<span>' + esc(m.time) + '</span><span>' + m.len + ' B</span></div>'
        + '<div class="fm-body">' + esc(m.payload) + '</div></div>';
    }).join('') + '</div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="follow-copy">复制重组文本</button>'
    + '<button class="btn" data-act="select-packet" data-id="' + pkts[0].seq + '">定位首包</button>'
    + '<button class="btn" data-act="panel" data-value="editpkt">编辑封包</button></div>'
    + '<div class="note-strip">流重组在只读缓冲区完成，缺失段会显式标注«gap»，不会把不连续数据拼在一起；未解密的 TLS 只显示元数据。</div>';
  return '<h4 class="dp-title">追踪流<span class="tag">只读重组</span></h4>' + dpCols(side, main);
}

/* —— v3.24：编辑封包（弹窗）—— 校验与发送共用同一套规则，失败只提示不发送 —— */
function editChecks(){
  const ttl = String(EDIT_CFG.ttl), win = String(EDIT_CFG.win), pl = String(EDIT_CFG.payload == null ? '' : EDIT_CFG.payload);
  return [
    (/^\d+$/.test(ttl) && Number(ttl) >= 1 && Number(ttl) <= 255)
      ? { ok:true, text:'IP.TTL 合法（1–255）' }
      : { ok:false, text:'IP.TTL 非法：' + ttl + '（应为 1–255 的整数）' },
    (/^\d+$/.test(win) && Number(win) >= 0 && Number(win) <= 65535)
      ? { ok:true, text:'TCP.Window 合法（0–65535）' }
      : { ok:false, text:'TCP.Window 非法：' + win + '（应为 0–65535 的整数）' },
    (pl.length >= 1 && pl.length <= 64)
      ? { ok:true, text:'Payload ' + pl.length + ' B · 已同步 Content-Length' }
      : { ok:false, text:pl.length ? ('Payload 过长：' + pl.length + ' B（单包上限 64 B）') : 'Payload 不能为空' }
  ];
}
function panelEditPkt(){
  const pkt = PACKETS.find(x => x.seq === state.detailId) || PACKETS[0];
  const ck = editChecks();
  const okAll = ck.every(c => c.ok);
  const okN = ck.filter(c => c.ok).length;
  const cell = (i, label, cur, ctrl) => '<tr><td>' + label + '</td><td class="mono">' + esc(cur) + '</td><td>' + ctrl + '</td>'
    + '<td><span class="chk-val ' + (ck[i].ok ? 'ok' : 'bad') + '">' + (ck[i].ok ? '✓ ' : '⚠ ') + esc(ck[i].text) + '</span></td></tr>';
  const side = '<h5 class="dp-sub">目标包</h5>'
    + (pkt ? '<div class="edit-target"><b>#' + pkt.seq + ' · ' + esc(pkt.proto) + '</b>'
        + '<span class="mono">' + esc(pkt.src) + ' → ' + esc(pkt.dst) + '</span>'
        + '<span class="mono">' + esc(pkt.method || '—') + ' ' + esc(pkt.url || '') + '</span>'
        + '<span class="dp-hint">归属 ' + esc(OWNER_LABEL[pkt.owner] || pkt.owner) + ' · ' + pkt.len + ' B · ' + esc(pkt.time) + '</span></div>'
        + '<div class="dp-actions"><button class="btn" data-act="select-packet" data-id="' + pkt.seq + '">在列表中选中</button>'
        + '<button class="btn" data-act="open-bin" data-id="' + pkt.seq + '">打开字节查看器</button></div>'
      : '<p class="dp-hint">当前会话没有包。</p>')
    + '<div class="note-strip">原始包始终保留在会话里：发送的是改后副本（追加尾部、标记 ModificationStage），不会覆盖原包。</div>';
  const main = '<h5 class="dp-sub">字段编辑</h5>'
    + '<table class="tiny-table edit-table"><thead><tr><th style="width:82px">字段</th><th style="width:72px">当前值</th><th>改为</th><th style="width:190px">校验</th></tr></thead><tbody>'
    + cell(0, 'IP.TTL', '64', '<input class="inp" data-field="edit.ttl" value="' + esc(String(EDIT_CFG.ttl)) + '" inputmode="numeric" aria-label="IP.TTL">')
    + cell(1, 'TCP.Window', '64240', '<input class="inp" data-field="edit.win" value="' + esc(String(EDIT_CFG.win)) + '" inputmode="numeric" aria-label="TCP.Window">')
    + cell(2, 'Payload', '12 B', '<textarea class="inp" data-field="edit.payload" aria-label="Payload">' + esc(String(EDIT_CFG.payload)) + '</textarea>')
    + '</tbody></table>'
    + '<div class="dp-actions"><button class="btn primary" data-act="edit-send" ' + (okAll ? '' : 'disabled') + '>校验并发送</button>'
    + '<button class="btn" data-act="edit-reset">恢复原值</button></div>'
    + (EDIT_CFG.status ? '<div class="send-status' + (/^⚠/.test(EDIT_CFG.status) ? ' warn' : '') + '">' + esc(EDIT_CFG.status) + '</div>'
      : '<p class="dp-hint">改完字段失焦即校验（data-field="edit.*" 写回 EDIT_CFG）；校验失败只提示、不发送，与拦截器共用同一套校验器。</p>')
    + '<div class="note-strip">校验通过后统一重算 IP / TCP 校验和；长度变化需同步 Content-Length（长度前缀由解析层给出）。</div>';
  return '<h4 class="dp-title">编辑封包<span class="tag">校验后发送</span></h4>'
    + kpiRow([['目标包', pkt ? '#' + pkt.seq : '—'], ['字段', ck.length + ' 项'], ['校验通过', okN + ' / ' + ck.length], ['状态', okAll ? '可发送' : '禁止发送']])
    + dpCols(side, main);
}

/* —— v3.24：批量重放（弹窗）—— */
function panelReplay(){
  const schemes = REPLAY_SCHEMES;
  const run = state.replayRun || null;
  const idx = Math.min(Math.max(0, state.replaySel || 0), schemes.length - 1);
  const sc = schemes[idx];
  const running = !!(run && run.running);
  const total = run && run.total ? run.total : (sc.loop === '单次' ? sc.pkts.length : (sc.count || 4));
  const done = run ? Math.min(run.sent, total) : 0;
  /* v3.26：方案列表支持过滤（保留原下标作为 replay-pick 的 data-value）；无匹配给空状态 */
  const q = dpQueryOf('replay');
  const shown = schemes.map((s, i) => ({ s, i })).filter(x => dpFilterHit('replay', x.s.name + ' ' + x.s.loop + ' ' + x.s.count));
  const side = '<h5 class="dp-sub">方案列表<span class="dp-count">' + dpCountText('replay', shown.length, schemes.length) + '</span></h5>'
    + dpFilter('replay', '过滤：方案名 / 循环方式')
    + '<div class="dp-list" data-scroll="replaylist">' + (shown.length
      ? shown.map(x => dpItem(x.i === idx, 'replay-pick', x.i, x.s.name, x.s.loop + ' · ' + (x.s.count ? x.s.count + ' 次' : '不限次') + ' · ' + x.s.pkts.length + ' 包')).join('')
      : dpEmpty('search', '没有匹配的方案', '当前过滤「' + q + '」无命中；换个关键词或清除过滤。',
          '<button class="btn" data-act="panel-filter-clear" data-panel="replay">清除过滤</button>')) + '</div>'
    + '<div class="dp-actions"><button class="btn" data-act="toast" data-msg="原型不保存方案；正式实现由 ISenderSchemeStore 持久化（LoopMode / SendNumber / SendIntervalMin-Max）">保存方案</button></div>';
  const main = '<h5 class="dp-sub">' + esc(sc.name) + '</h5>'
    + kpiRow([['包', sc.pkts.length], ['循环', sc.loop], ['次数', sc.count ? sc.count : '不限'],
      ['间隔', sc.iMin === sc.iMax ? (sc.iMin ? sc.iMin + ' ms' : '—') : (sc.iMin + '–' + sc.iMax + ' ms')]])
    + '<div class="tool-out">' + esc(sc.pkts.join('\n')) + '</div>'
    + (sc.wait ? '<label class="chk"><input type="checkbox" checked disabled>等待响应后再发下一条</label>' : '')
    + (run ? '<div class="bar" title="已发 ' + done + ' / ' + total + '"><i style="width:' + Math.max(2, Math.round(done / total * 100)) + '%"></i></div>' : '')
    + '<div class="dp-actions"><button class="btn primary" data-act="replay-run" ' + (running ? 'disabled' : '') + '>开始重放</button>'
    + '<button class="btn" data-act="replay-stop" ' + (running ? '' : 'disabled') + '>停止</button></div>'
    + (run && run.status ? '<div class="send-status' + (/^⚠/.test(run.status) ? ' warn' : '') + '">' + esc(run.status) + '</div>'
      : '<p class="dp-hint">按方案循环 / 次数 / 间隔（区间内随机抖动）逐条发送；发送包追加尾部并标记来源。</p>')
    + '<div class="note-strip">间隔为随机区间（含抖动），避免固定节奏被服务端风控识别；发送前可选「先清空会话」。</div>';
  return '<h4 class="dp-title">批量重放<span class="tag">' + (running ? '发送中' : '就绪') + '</span></h4>' + dpCols(side, main);
}

/* —— v3.24：Mock 服务器（弹窗）—— */
function panelMockServer(){
  const rules = MOCK_RULES;
  const on = rules.filter(r => r.on).length;
  const hits = rules.reduce((s, r) => s + r.hits, 0);
  const rows = rules.length ? rules.map(r => '<tr' + (r.on ? '' : ' class="off"') + '>'
    + '<td>' + esc(r.name) + '</td>'
    + '<td class="mono">' + esc(r.method) + '</td>'
    + '<td class="mono">' + esc(r.path) + '</td>'
    + '<td class="mono">' + r.status + ' ' + esc(r.type) + '</td>'
    + '<td class="mono">' + r.delay + ' ms</td>'
    + '<td class="mono">' + r.hits + '</td>'
    + '<td><button class="row-act' + (r.on ? ' primary' : '') + '" data-act="mock-toggle" data-id="' + r.id + '">' + (r.on ? '停用' : '启用') + '</button>'
    + '<button class="row-act" data-act="mock-del" data-id="' + r.id + '">删除</button></td></tr>').join('')
    : '<tr><td colspan="7">暂无 Mock 规则：点「新增规则」创建（默认停用，启用后随服务监听生效）。</td></tr>';
  const side = '<h5 class="dp-sub">本地服务</h5>'
    + '<div class="dp-row"><label>端口</label><div class="grow"><input class="inp" data-field="mock.port" value="' + esc(String(MOCK_CFG.port)) + '" inputmode="numeric" aria-label="Mock 端口"></div></div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="mock-svc">' + (MOCK_CFG.on ? '停止 Mock 服务' : '启动 Mock 服务') + '</button>'
    + '<button class="btn" data-act="mock-add">新增规则</button></div>'
    + '<div class="note-strip">Mock 与「Mock 回复」（单包级）区别：前者是独立监听端口，后者只对已抓到的请求返回。服务默认关闭，仅回环监听。</div>'
    + '<p class="dp-hint">请求示例：<span class="mono">curl -s http://127.0.0.1:' + esc(String(MOCK_CFG.port)) + '/api/user</span></p>';
  const main = '<h5 class="dp-sub">响应规则<span class="dp-count">' + rules.length + '</span></h5>'
    + kpiRow([['服务', MOCK_CFG.on ? '监听中' : '已停止'], ['规则', rules.length], ['启用', on], ['命中', hits]])
    + '<table class="tiny-table mock-table"><thead><tr><th>名称</th><th style="width:52px">方法</th><th style="width:96px">路径</th><th style="width:126px">响应</th><th style="width:58px">延迟</th><th style="width:42px">命中</th><th style="width:96px">操作</th></tr></thead><tbody>'
    + rows + '</tbody></table>'
    + '<p class="dp-hint">规则按「方法 + 路径」精确匹配；延迟模拟慢接口，命中计数用于确认前端是否真的走到 Mock。</p>'
    + '<div class="dp-actions"><button class="btn" data-act="panel" data-value="webmock">Mock 回复（单包级）</button>'
    + '<button class="btn" data-act="panel" data-value="webhttp">HTTP 发送器</button></div>';
  return '<h4 class="dp-title">Mock 服务器<span class="tag">' + (MOCK_CFG.on ? ('监听 ' + MOCK_CFG.port) : '已停止') + '</span></h4>' + dpCols(side, main);
}

/* —— v3.24：代码生成（弹窗）—— 左选请求、右按语言生成；模板与「HTTP 发送/API 测试」共用请求模型 —— */
const CODEGEN_LANGS = [['curl', 'curl'], ['python', 'Python'], ['js', 'JavaScript'], ['go', 'Go']];
function codegenReqs(){ return PACKETS.filter(p => p.method && p.method !== '—' && p.url).slice(0, 10); }
function codegenSnippet(lang, p){
  const method = p.method || 'GET';
  const url = /^[a-z]+:\/\//i.test(p.url) ? p.url : ('https://' + p.url);
  const host = (url.match(/^https?:\/\/([^/?#]+)/) || [])[1] || '';
  const body = (method === 'POST' || method === 'PUT') ? '{"hello":"netlens"}' : '';
  const head = (lang === 'python' ? '# ' : lang === 'go' ? '// ' : '') + '来源 #' + p.seq + ' · ' + method + ' ' + (host || p.url) + '（原型示意：不含 Cookie / Authorization）\n';
  if (lang === 'python'){
    return head + 'import requests\n\nurl = "' + url + '"\nheaders = {"User-Agent": "NetLens"}\n'
      + (body ? 'payload = ' + body + '\nresp = requests.request("' + method + '", url, headers=headers, json=payload, timeout=10)\n'
        : 'resp = requests.request("' + method + '", url, headers=headers, timeout=10)\n')
      + 'print(resp.status_code)\nprint(resp.text)';
  }
  if (lang === 'js'){
    return head + 'const res = await fetch("' + url + '", {\n  method: "' + method + '",\n  headers: { "User-Agent": "NetLens" }'
      + (body ? ',\n  body: JSON.stringify(' + body + ')' : '') + '\n});\nconsole.log(res.status, await res.text());';
  }
  if (lang === 'go'){
    return head + 'req, _ := http.NewRequest("' + method + '", "' + url + '", ' + (body ? 'strings.NewReader(`' + body + '`)' : 'nil') + ')\n'
      + 'req.Header.Set("User-Agent", "NetLens")\n'
      + 'resp, err := (&http.Client{ Timeout: 10 * time.Second }).Do(req)\n'
      + 'if err != nil { log.Fatal(err) }\n'
      + 'defer resp.Body.Close()';
  }
  return head + 'curl -X ' + method + ' "' + url + '" \\\n  -H "User-Agent: NetLens"'
    + (body ? ' \\\n  -H "Content-Type: application/json" \\\n  -d \'' + body + '\'' : '');
}
function panelCodegen(){
  const reqs = codegenReqs();
  const lang = state.codegenLang || 'curl';
  const pkt = reqs.find(p => p.seq === state.codegenSeq) || reqs[0];
  const langLabel = (CODEGEN_LANGS.find(l => l[0] === lang) || CODEGEN_LANGS[0])[1];
  /* v3.26：来源列表支持按方法 / URL / 序号过滤；无来源与无匹配分别给空状态 */
  const q = dpQueryOf('codegen');
  const shown = reqs.filter(p => dpFilterHit('codegen', p.method + ' ' + (p.url || '') + ' #' + p.seq + ' ' + p.proto));
  const side = '<h5 class="dp-sub">生成来源<span class="dp-count">' + dpCountText('codegen', shown.length, reqs.length) + '</span></h5>'
    + (reqs.length ? dpFilter('codegen', '过滤：方法 / URL / 序号') : '')
    + '<div class="dp-list" data-scroll="codegenreq">' + (reqs.length
      ? (shown.length
          ? shown.map(p => dpItem(!!(pkt && p.seq === pkt.seq), 'codegen-pick', p.seq, p.method + ' ' + (p.url || ''),
              '#' + p.seq + ' · ' + p.proto + ' · ' + p.len + ' B')).join('')
          : dpEmpty('search', '没有匹配的请求', '当前过滤「' + q + '」无命中；换个关键词或清除过滤。',
              '<button class="btn" data-act="panel-filter-clear" data-panel="codegen">清除过滤</button>'))
      : dpEmpty('cube', '当前会话没有带方法与 URL 的请求', '先抓一条 HTTP 请求，或切到 Web 页（本地代理 + HTTPS 解密）。',
          '<button class="btn primary" data-act="page" data-value="web">去 Web 抓包</button>')) + '</div>';
  const main = '<div class="code-head">' + seg(CODEGEN_LANGS, lang, 'codegen-lang')
    + '<button class="btn primary" data-act="codegen-copy" ' + (pkt ? '' : 'disabled') + '>复制代码</button></div>'
    + (pkt ? kpiRow([['语言', langLabel], ['方法', pkt.method], ['来源', '#' + pkt.seq], ['变量', '环境 baseUrl · token']]) : '')
    + '<div class="code-block"><pre>' + esc(pkt ? codegenSnippet(lang, pkt) : '（没有可生成的请求）') + '</pre></div>'
    + '<div class="dp-actions"><button class="btn" data-act="panel" data-value="webhttp">去 HTTP 发送器</button>'
    + '<button class="btn" data-act="panel" data-value="collection">集合与环境</button>'
    + '<button class="btn" data-act="copy-panel-text" data-name="代码生成">复制面板文本</button></div>'
    + '<div class="note-strip">生成结果与「HTTP 发送/API 测试」共用同一份请求模型，改一处两边同步；原型模板只带方法 / URL / 示例体，不写 Cookie 与凭证。</div>';
  return '<h4 class="dp-title">代码生成<span class="tag">' + (pkt ? ('#' + pkt.seq) : '无来源') + '</span></h4>' + dpCols(side, main);
}

/* 面板分发（显式表，无反射；未知面板显示原因而不是空白） */
const PANEL_BODY = {
  detail:panelDetail, packet:panelPacket, stats:panelStats, intercept:panelIntercept, modifier:panelModifier,
  composer:panelComposer, http:panelHttp, responder:panelResponder, values:panelValues, redirect:panelRedirect,
  compare:panelCompare, toolbox:panelToolbox, log:panelLog, mcp:panelMcp, api:panelApi, webhook:panelWebhook,
  forwarder:panelForwarder, decoder:panelDecoder, home:panelHome,
  nic:panelNic, protocols:panelProtocols, endpoints:panelEndpoints, expert:panelExpert,
  follow:panelFollow, editpkt:panelEditPkt, replay:panelReplay, mockserver:panelMockServer, codegen:panelCodegen
};
