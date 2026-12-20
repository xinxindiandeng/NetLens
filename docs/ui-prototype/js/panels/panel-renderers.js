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
function rulePanel(kind, title, hint, withCond){
  const on = (RULE_DB[kind] || []).filter(r => r.on).length;
  return '<h4 class="dp-title">' + esc(title) + '<span class="tag">' + on + ' 启用</span></h4>'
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
    + detailTags(pkt) + detailKv(pkt) + detailNote(pkt) + detailActions(pkt);
}

/* —— 面板 2：封包（五页签）—— */
function panelPacket(){
  const pkt = PACKETS.find(x => x.seq === state.detailId) || PACKETS[0];
  const tab = state.pktTab || 'bytes';
  const head = '<h4 class="dp-title">封包 #' + pkt.seq + '<span class="tag">' + esc(pkt.proto) + '</span></h4>'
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
  return '<h4 class="dp-title">数据流量<span class="tag">' + esc(period) + ' 桶</span></h4>'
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
  return rulePanel('intercept', '拦截器', '规则仅在断点/拦截模式生效；空条件不可启用。', 'intercept')
    + '<div class="dp-sec"><h5>拦截队列 · ' + q.length + ' 待决</h5>'
    + (q.length ? q.map(x => '<div class="rule"><span class="ridx">#' + x.seq + '</span><span class="rn">' + esc(x.summary) + '</span>'
        + '<button class="icon-xs" data-act="queue-pass" data-id="' + x.id + '" title="放行">' + ic('check', 11) + '</button>'
        + '<button class="icon-xs" data-act="queue-drop" data-id="' + x.id + '" title="丢弃">' + ic('x', 11) + '</button></div>').join('')
      : '<p class="dp-hint">队列为空。断点开启后命中的请求会出现在这里（可批量放行/丢弃/改后放行）。</p>')
    + '</div>'
    + '<div class="note-strip">修复参考软件的“全局静默失效”：WebHook 接管时只按域让位，并在此显示接管状态与恢复入口（§26.4.7 / R15）。</div>';
}
function panelModifier(){ return rulePanel('modifier', '修改器', '规则按序号执行；执行仍走 ModificationPlan → 校验 → 修复 → 提交（§13）。', 'modifier'); }
function panelResponder(){ return rulePanel('responder', '回复器', '命中后自动回发；每流每分钟上限 60 次，防回发风暴。', 'responder'); }
function panelRedirect(){ return rulePanel('redirect', '重定向', '原地址支持 * 通配；目标不可达明确失败，不静默回退（RUL-200x）。', 'redirect'); }

/* —— 面板 6：发送器 —— */
function panelComposer(){
  const s = SENDER;
  const items = s.items.map((it, i) => '<div class="rule"><span class="ridx">' + (i + 1) + '</span><span class="rn">' + esc(it.label) + '</span>'
    + '<button class="icon-xs" data-act="sender-del" data-id="' + it.id + '" aria-label="移除">' + ic('x', 11) + '</button></div>').join('');
  return '<h4 class="dp-title">发送器<span class="tag">' + (s.running ? '发送中' : '就绪') + '</span></h4>'
    + seg([['tcp','TCP协议'],['udp','UDP协议'],['ws','WebSocket']], s.proto, 'sender-proto')
    + sec('方案与封包', items + '<div class="dp-row" style="margin-top:4px"><div class="grow"><input class="inp" data-field="sender.scheme" value="' + esc(s.scheme) + '" aria-label="方案名称"></div></div>'
      + '<div class="dp-actions"><button class="btn" data-act="sender-add">添加当前包</button><button class="btn" data-act="sender-add-raw">添加明文包</button><button class="btn" data-act="sender-clear">清空</button></div>')
    + sec('循环与间隔', seg([['list','列表循环'],['one','逐个循环']], s.loop, 'sender-loop')
      + '<div class="dp-row"><label>循环次数</label><div class="grow"><input class="inp" data-field="sender.count" value="' + s.count + '" inputmode="numeric" aria-label="循环次数（0 = 无限制）"></div></div>'
      + '<div class="dp-row"><label>间隔 ms</label><div class="grow"><input class="inp" data-field="sender.iMin" value="' + s.iMin + '" aria-label="最小间隔"></div>'
      + '<span class="dp-hint">–</span><div class="grow"><input class="inp" data-field="sender.iMax" value="' + s.iMax + '" aria-label="最大间隔"></div></div>')
    + '<div class="dp-actions">'
    + '<button class="btn primary" data-act="sender-start" ' + (s.running || !s.items.length ? 'disabled' : '') + '>开始发送</button>'
    + '<button class="btn" data-act="sender-stop" ' + (s.running ? '' : 'disabled') + '>停止</button></div>'
    + '<p class="dp-hint">已发 ' + s.sent + ' · 失败 ' + s.failed + ' · 发送包追加尾部并标记来源（ModificationStage）。</p>';
}

/* —— 面板 7：HTTP 发送器 —— */
function panelHttp(){
  const h = HTTP_SENDER;
  return '<h4 class="dp-title">HTTP 发送器<span class="tag">' + (h.running ? '发送中' : '就绪') + '</span></h4>'
    + '<div class="dp-row"><label>方法</label><div class="grow"><select class="inp" data-field="http.method" aria-label="方法">'
    + ['GET','POST','PUT','DELETE'].map(m => '<option ' + (h.method === m ? 'selected' : '') + '>' + m + '</option>').join('') + '</select></div></div>'
    + '<div class="dp-row"><label>URL</label><div class="grow"><input class="inp" data-field="http.url" value="' + esc(h.url) + '" aria-label="URL"></div></div>'
    + sec('请求头', '<textarea class="inp" data-field="http.headers" aria-label="请求头">' + esc(h.headers) + '</textarea>')
    + sec('请求体', '<textarea class="inp" data-field="http.body" aria-label="请求体">' + esc(h.body) + '</textarea>')
    + '<div class="dp-actions"><button class="btn primary" data-act="http-send" ' + (h.running ? 'disabled' : '') + '>开始发送</button>'
    + '<button class="btn" data-act="http-stop" ' + (h.running ? '' : 'disabled') + '>停止</button>'
    + '<button class="btn" data-act="http-add">加入方案</button></div>'
    + (h.resp ? '<div class="tool-out">' + esc(h.resp) + '</div>' : '<p class="dp-hint">非幂等方法不自动重试；响应可回抓关联（RecaptureCorrelationService）。</p>');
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
function panelValues(){
  const rows = VALUES.map(v => '<div class="rule"><span class="ridx">' + (v.kind === 'simple' ? '值' : v.kind === 'packet' ? '包' : '式') + '</span>'
    + '<span class="rn" title="' + esc(v.src) + '">' + esc(v.name) + ' = ' + esc(v.result) + '</span>'
    + '<button class="icon-xs" data-act="value-eval" data-id="' + v.id + '" title="重新求值">' + ic('play', 11) + '</button>'
    + '<button class="icon-xs" data-act="value-del" data-id="' + v.id + '" title="删除">' + ic('x', 11) + '</button></div>').join('');
  return '<h4 class="dp-title">取值器<span class="tag">' + VALUES.length + ' 个值</span></h4>'
    + '<p class="dp-hint">白名单表达式：仅数字与 + - * / 与 {引用}；保存时检测循环引用，单次求值步数上限 10k。</p>'
    + '<div class="dp-sec">' + rows + '</div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="value-add">添加表达式</button><button class="btn" data-act="value-io">导入/导出</button></div>';
}

/* —— 面板 11：封包比对 —— */
function panelCompare(){
  const c = COMPARE;
  let body = '<p class="dp-hint">左右最多各 64KB，超限截断提示（CMP-2001）；隐藏无差异行只显示差异块。</p>'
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
  const ctx = PROTO_FAMILIES.map(f => '<button class="pctx ' + (fam === f.id ? 'on' : '') + '" data-act="proto-focus" data-value="' + f.id + '" title="' + esc(f.chips.join(' / ')) + '">' + esc(f.name) + '</button>').join('');
  const head = '<h4 class="dp-title">工具箱<span class="tag">按协议自适应</span></h4>'
    + '<p class="dp-hint">当前协议：<b>' + esc(famDef.name) + '</b>（' + esc((curPkt() || {}).proto || '—') + '）· 选中包变化会自动切换；点击协议族可锁定。'
    + '「通用」组保留与协议无关的编码/进制/压缩等工具。</p>'
    + '<div class="proto-ctx">' + ctx + '</div>'
    + '<div class="toolgrid">'
    + '<button class="tool-tab ' + (g === 'general' ? 'on' : '') + '" data-act="tool-group" data-value="general">通用</button>'
    + PROTO_FAMILIES.map(f => '<button class="tool-tab ' + (g === f.id ? 'on' : '') + '" data-act="tool-group" data-value="' + f.id + '">' + esc(f.name) + '</button>').join('')
    + '</div>';
  if (g === 'general'){
    /* 默认停在「通用」组；给一个一步跳到当前协议工具的入口，免得用户以为工具箱只有编解码 */
    const n = (PROTO_TOOLSETS[fam] || []).length;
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
  return '<h4 class="dp-title">日志<span class="tag">' + rows.length + ' / ' + LOGS.length + '</span></h4>'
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
  return '<h4 class="dp-title">WebHook<span class="tag">' + (on ? '运行中' : '已停止') + '</span></h4>'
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
    + '<div class="dp-row"><label>并发数</label><div class="grow"><input class="inp" data-field="fwd.conc" value="' + FWD_CFG.conc + '" aria-label="并发数"></div>'
    + '<label style="min-width:auto">队列</label><div class="grow"><input class="inp" data-field="fwd.queue" value="' + FWD_CFG.queue + '" aria-label="队列上限"></div></div>'
    + '<div class="dp-row"><label>目标地址</label><div class="grow"><input class="inp" data-field="fwd.target" value="' + esc(FWD_CFG.target) + '" aria-label="转发目标"></div></div>'
    + '<div class="dp-actions"><button class="btn primary" data-act="svc-toggle" data-svc="forwarder">' + (on ? '停止转发' : '启用转发') + '</button>'
    + '<button class="btn" data-act="fwd-test">测试转发</button></div>'
    + '<div class="dp-sec"><h5>转发规则</h5>' + ruleList('forwarder') + '</div>'
    + '<p class="dp-hint">有界队列；队满丢弃并计数（当前丢弃 ' + FWD_CFG.dropped + '）。转发不阻塞抓包管线。</p>';
}

/* —— 面板 18：解码器 —— */
function panelDecoder(){
  const d = DECODERS.find(x => x.id === DEC_TEST.id) || DECODERS[0];
  return '<h4 class="dp-title">解码器管理<span class="tag">' + DECODERS.length + ' 个</span></h4>'
    + '<div class="dp-sec first">' + DECODERS.map(x => '<div class="rule ' + (x.id === d.id ? '' : 'off') + '">'
        + '<span class="rn" title="' + esc(x.desc) + '">' + esc(x.name) + ' · ' + esc(x.type) + '</span>'
        + '<span class="ridx">v' + esc(x.ver) + '</span>'
        + '<button class="icon-xs" data-act="decoder-pick" data-id="' + x.id + '" aria-label="用于测试">' + ic('play', 11) + '</button></div>').join('') + '</div>'
    + sec('测试区 · ' + d.name, '<textarea class="inp" data-field="decTest.input" aria-label="测试输入">' + esc(DEC_TEST.input) + '</textarea>'
      + '<div class="dp-actions"><button class="btn primary" data-act="decoder-run" data-dir="decode">解码 &gt;&gt;</button>'
      + '<button class="btn" data-act="decoder-run" data-dir="encode">&lt;&lt; 编码</button></div>'
      + '<div class="tool-out">' + esc(DEC_TEST.out || '测试区只处理输入，不触碰真实流量') + '</div>');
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

/* 面板分发（显式表，无反射；未知面板显示原因而不是空白） */
const PANEL_BODY = {
  detail:panelDetail, packet:panelPacket, stats:panelStats, intercept:panelIntercept, modifier:panelModifier,
  composer:panelComposer, http:panelHttp, responder:panelResponder, values:panelValues, redirect:panelRedirect,
  compare:panelCompare, toolbox:panelToolbox, log:panelLog, mcp:panelMcp, api:panelApi, webhook:panelWebhook,
  forwarder:panelForwarder, decoder:panelDecoder, home:panelHome,
  nic:panelNic, protocols:panelProtocols, endpoints:panelEndpoints, expert:panelExpert
};
