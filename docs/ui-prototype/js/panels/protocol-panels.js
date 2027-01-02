/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 协议自适应面板：网卡与 BPF、协议分层统计、端点统计、专家信息
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */

/* —— 面板：网卡与捕获过滤器（仅网卡模式；Wireshark 式 Interface + BPF） —— */
function panelNic(){
  const cur = curNic();
  const rows = NICS.map(n => '<tr class="' + (n.id === state.nicId ? 'on' : '') + '" data-act="nic-select" data-id="' + n.id + '">'
    + '<td><b>' + esc(n.name) + '</b><div class="mono" style="font-size:9.5px;color:var(--tk-muted)">' + esc(n.desc) + '</div></td>'
    + '<td class="mono">' + esc(n.ipv4) + '</td>'
    + '<td class="mono">' + esc(n.mac) + '</td>'
    + '<td><span class="tag" style="height:15px;font-size:8.5px">' + (n.up ? '在线' : '未连接') + '</span></td>'
    + '<td class="mono">' + esc(n.rate) + '</td></tr>').join('');
  const presets = BPF_PRESETS.map(([k, label, expr]) =>
    '<button class="pctx ' + (NIC_CFG.bpfPreset === k ? 'on' : '') + '" data-act="bpf-preset" data-value="' + k + '" title="' + esc(expr || '空过滤器 = 全部流量') + '">' + esc(label) + '</button>').join('');
  const upN = NICS.filter(n => n.up).length;
  return '<h4 class="dp-title">网卡与过滤器<span class="tag">网卡模式</span></h4>'
    + kpiRow([['网卡', NICS.length], ['在线', upN], ['当前', cur.name], ['快照', Math.round((NIC_CFG.snaplen || 0) / 1024) + ' KB']])
    + '<table class="tiny-table nic-table"><thead><tr><th>接口</th><th style="width:88px">IPv4</th><th style="width:110px">MAC</th><th style="width:44px">状态</th><th style="width:52px">速率</th></tr></thead><tbody>' + rows + '</tbody></table>'
    + '<div class="dp-sec"><h5>捕获参数（' + esc(cur.name) + '）</h5>'
    + '<label class="chk"><input type="checkbox" data-field="nic.promisc" ' + (NIC_CFG.promisc ? 'checked' : '') + '>混杂模式（接收非本机目的帧）</label>'
    + '<label class="chk"><input type="checkbox" data-field="nic.immediate" ' + (NIC_CFG.immediate ? 'checked' : '') + '>立即模式（低延迟，抓包时略增 CPU）</label>'
    + dlgRow('快照长度', '<select class="inp" data-field="nic.snaplen">'
      + [65535, 262144, 1048576].map(v => '<option value="' + v + '" ' + (NIC_CFG.snaplen === v ? 'selected' : '') + '>' + (v / 1024) + ' KB</option>').join('')
      + '</select>')
    + dlgRow('内核缓冲', '<select class="inp" data-field="nic.buffer">'
      + [32, 64, 128, 256].map(v => '<option value="' + v + '" ' + (NIC_CFG.buffer === v ? 'selected' : '') + '>' + v + ' MB</option>').join('')
      + '</select>')
    + '</div>'
    + '<div class="dp-sec"><h5>BPF 捕获过滤器</h5>'
    + '<input class="inp mono" data-field="nic.bpf" value="' + esc(NIC_CFG.bpf) + '" placeholder="留空 = 全部流量" aria-label="BPF 过滤器">'
    + '<div class="proto-ctx">' + presets + '</div>'
    + '<p class="dp-hint">' + esc(BPF_FIELDS) + '</p>'
    + '<div class="note-strip">过滤器在网卡驱动层生效（只减少送入解析的包，不改变捕获语义）；语法错误拒绝启动并提示（NIC-2001）。应用模式请在左栏「应用选择器」按进程限定。</div>'
    + '</div>'
    + '<div class="dp-actions"><button class="btn" data-act="open-dialog" data-dialog="nic">网卡对话框…</button>'
    + '<button class="btn primary" data-act="capture-restart">应用并重新开始</button></div>';
}

/* —— 面板：协议分层统计（Protocol Hierarchy） —— */
function panelProtocols(){
  const rows = PROTO_TREE.map(r => '<tr>'
    + '<td class="mono" style="padding-left:' + ((r.name.indexOf('/') >= 0 ? 10 : 0) + (r.layer === '应用' ? 10 : 0)) + 'px">' + esc(r.name) + '</td>'
    + '<td><span class="tag" style="height:15px;font-size:8.5px">' + esc(r.layer) + '</span></td>'
    + '<td class="mono">' + r.packets.toLocaleString('en-US') + '</td>'
    + '<td class="mono">' + fmtSize(r.bytes) + '</td>'
    + '<td style="width:104px"><div class="bar"><i style="width:' + Math.max(2, r.pct) + '%"></i></div></td>'
    + '<td class="mono" style="width:44px;text-align:right">' + r.pct + '%</td></tr>').join('');
  return '<h4 class="dp-title">协议分层<span class="tag">Protocol Hierarchy</span></h4>'
    + kpiRow([['协议', PROTO_TREE.length], ['包', (PROTO_TREE[0] || { packets: 0 }).packets.toLocaleString('en-US')],
        ['字节', fmtSize((PROTO_TREE[0] || { bytes: 0 }).bytes)], ['应用层', PROTO_TREE.filter(r => r.layer === '应用').length]])
    + '<p class="dp-hint">按协议栈自下而上统计（Frame → 链路 → 网络 → 传输 → 应用）；占比按字节。与网卡/应用模式无关，始终只读。</p>'
    + '<table class="tiny-table proto-table"><thead><tr><th>协议</th><th style="width:44px">层</th><th style="width:52px">包</th><th style="width:62px">字节</th><th style="width:104px">占比</th><th style="width:44px">%</th></tr></thead><tbody>' + rows + '</tbody></table>'
    + '<div class="dp-actions"><button class="btn" data-act="copy-panel-text" data-name="协议分层">复制表格</button>'
    + '<button class="btn" data-act="panel" data-value="endpoints">端点统计</button>'
    + '<button class="btn" data-act="panel" data-value="expert">专家信息</button></div>';
}

/* —— 面板：端点统计（Endpoints） —— */
function panelEndpoints(){
  const kind = state.endpointKind || 'all';
  const rows = ENDPOINTS.filter(e => kind === 'all' || e.kind === kind).map(e => '<tr>'
    + '<td class="mono">' + esc(e.addr) + '</td>'
    + '<td><span class="tag" style="height:15px;font-size:8.5px">' + esc(e.proto) + '</span></td>'
    + '<td class="mono">' + e.pkts.toLocaleString('en-US') + '</td>'
    + '<td class="mono">' + fmtSize(e.bytes) + '</td>'
    + '<td style="width:96px"><div class="bar"><i style="width:' + Math.max(2, e.pct) + '%"></i></div></td>'
    + '<td class="mono" style="text-align:right">' + e.pct + '%</td></tr>').join('');
  return '<h4 class="dp-title">端点统计<span class="tag">Endpoints</span></h4>'
    + kpiRow([['端点', ENDPOINTS.length], ['远端', ENDPOINTS.filter(e => e.kind === 'ip').length],
        ['本机', ENDPOINTS.filter(e => e.kind === 'local').length], ['总字节', fmtSize(ENDPOINTS.reduce((s, e) => s + e.bytes, 0))]])
    + seg([['all', '全部'], ['ip', '远端'], ['local', '本机']], kind, 'endpoint-kind')
    + (rows ? '<table class="tiny-table"><thead><tr><th>端点</th><th style="width:44px">协议</th><th style="width:52px">包</th><th style="width:62px">字节</th><th style="width:96px">占比</th><th style="width:40px">%</th></tr></thead><tbody>' + rows + '</tbody></table>'
      : dpEmpty('diag', '没有该类型的端点', '切换「全部 / 远端 / 本机」查看其它端点。'))
    + '<p class="dp-hint">端点按 IP:端口 聚合（不解析域名）；点击行可在包列表按该端点筛选（原型示意）。</p>';
}

/* —— 面板：专家信息（Expert Info） —— */
function panelExpert(){
  const lv = state.expertLevel || 'all';
  const rows = EXPERTS.filter(e => lv === 'all' || e.lv === lv).map(e => {
    const l = EXPERT_LABEL[e.lv];
    return '<tr data-act="select-packet" data-id="' + e.seq + '">'
      + '<td><span class="stt ' + l.cls + '">' + l.label + '</span></td>'
      + '<td class="mono">' + esc(e.proto) + '</td>'
      + '<td>#' + e.seq + '</td>'
      + '<td>' + esc(e.text) + '</td></tr>';
  }).join('');
  return '<h4 class="dp-title">专家信息<span class="tag">' + EXPERTS.length + ' 条</span></h4>'
    + kpiRow([['条目', EXPERTS.length], ['错误', EXPERTS.filter(e => e.lv === 'error').length],
        ['警告', EXPERTS.filter(e => e.lv === 'warn').length], ['提示', EXPERTS.filter(e => e.lv === 'note').length]])
    + seg([['all', '全部'], ['error', '错误'], ['warn', '警告'], ['note', '提示']], lv, 'expert-level')
    + (rows ? '<table class="tiny-table expert-table"><thead><tr><th style="width:46px">级别</th><th style="width:64px">协议</th><th style="width:46px">包</th><th>说明</th></tr></thead><tbody>' + rows + '</tbody></table>'
      : dpEmpty('stop', '没有该级别的专家条目', '切换「全部 / 错误 / 警告 / 提示」查看其它条目。'))
    + '<p class="dp-hint">专家信息由确定性规则产生（顺序/协议合规/拦截状态），不依赖 AI；点击行跳到对应包。</p>'
    + '<div class="dp-actions"><button class="btn" data-act="export-panel-text" data-file="expert-info">导出</button></div>';
}
