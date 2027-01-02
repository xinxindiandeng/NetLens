/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* v3.9 微信与小程序工作台（UI 规范 §32）：桌面 / 移动渲染 + 动作路由
 * 页面是「一个页面四个页签」，不是第四条抓包通道；所有数据经只读 DTO 风格的对象渲染（原型内存版）。
 * 动作统一由 actions.js 的 doPanelAction 按 wx- 前缀转入 wxAction()。 */

function wxBadge(text, cls){ return '<span class="wx-badge ' + (cls || 'neutral') + '">' + esc(text) + '</span>'; }
function wxKindBadge(kind){
  const cls = kind === 'MMTLS' ? 'neutral' : kind === '小程序' ? 'accent' : 'muted';
  return '<span class="wx-badge ' + cls + '">' + esc(kind) + '</span>';
}
function wxDecryptBadge(decrypt){
  const cls = decrypt === '已解密' ? 'ok' : decrypt === '未解密' ? 'warn' : 'neutral';
  return '<span class="wx-badge ' + cls + '">' + esc(decrypt) + '</span>';
}
function wxFormatBadge(fmt){
  const cls = fmt === 'V1MMWX' ? 'accent' : fmt === 'DevTools' ? 'info' : 'neutral';
  return '<span class="wx-badge ' + cls + '">' + esc(fmt) + '</span>';
}
function wxStatusBadge(pkg){
  const st = WX_STATUS[pkg.status] || WX_STATUS.discovered;
  return '<span class="wx-badge ' + st.cls + '">' + st.label + '</span>';
}

function wxCurrentPkg(){ return wxPkgById(state.wxPkgId); }
function wxPkgFiles(pkgId){ return WX_FILES[pkgId] || []; }
function wxCurrentFile(pkgId){
  const files = wxPkgFiles(pkgId);
  return files.find(f => f.path === state.wxFile) || files[0] || null;
}
function wxCurrentFlow(){ return WX_FLOW.find(r => r.seq === state.wxFlowId) || null; }

/* —— 环境条（常显：版本 / 角色 / 能力 / 合规 / 预设抓包 / 刷新 / 存储） —— */
function wxEnvBar(){
  const e = WX_ENV;
  return '<div class="wx-env">'
    + '<div class="wx-env-main">'
    + '<span class="wx-env-title">微信 ' + esc(e.version) + '</span>'
    + e.roles.map(r => '<span class="wx-chip ' + (r.on ? 'on' : 'off') + '" title="' + (r.on ? '运行中' : '未发现') + '">' + esc(r.label) + '</span>').join('')
    + e.caps.map(c => '<span class="wx-chip ' + (c.neutral ? 'neutral' : 'ok') + '">' + ic('check', 10) + esc(c.label) + '</span>').join('')
    + '<span class="wx-chip ok">' + ic('check', 10) + '已授权</span>'
    + '</div>'
    + '<div class="wx-env-actions">'
    + WX_PRESETS.map(([id, label, hint]) => '<button class="btn' + (state.wxCapturePreset === id ? ' primary' : '') + '" data-act="wx-capture" data-value="' + id + '" title="' + esc(hint) + '">' + esc(label) + '</button>').join('')
    + '<button class="btn" data-act="wx-refresh">' + ic('pulse', 12) + '刷新</button>'
    + '<button class="btn" data-act="wx-storage-open">' + ic('cube', 12) + '存储</button>'
    + '</div></div>';
}

function wxTabsBar(){
  return '<div class="wx-tabs" role="tablist" aria-label="微信与小程序页签">'
    + WX_TABS.map(([k, label]) => '<button class="wx-tab ' + (state.wxTab === k ? 'on' : '') + '" role="tab" aria-selected="' + (state.wxTab === k) + '" data-act="wx-tab" data-value="' + k + '">'
      + esc(label) + (k === 'packages' ? '<span class="wx-tab-n">' + WX_PACKAGES.length + '</span>' : '') + '</button>').join('')
    + '</div>';
}

/* —— 页签 1：流量（复用应用工作台列 + 微信类型 / 解密徽标 + 解码侧栏） —— */
function wxFlowRow(row){
  const on = row.seq === state.wxFlowId;
  return '<tr class="wx-flow-row ' + (on ? 'on' : '') + '" data-act="wx-flow-pick" data-id="' + row.seq + '" aria-selected="' + on + '">'
    + '<td class="mono">' + row.seq + '</td>'
    + '<td class="mono">' + esc(row.time) + '</td>'
    + '<td>' + esc(row.method) + '</td>'
    + '<td>' + esc(row.proto) + '</td>'
    + '<td class="mono" title="' + esc(row.host) + '">' + esc(row.host) + '</td>'
    + '<td class="mono" title="' + esc(row.path) + '">' + esc(row.path) + '</td>'
    + '<td>' + wxKindBadge(row.kind) + '</td>'
    + '<td>' + wxDecryptBadge(row.decrypt) + '</td>'
    + '<td class="num">' + fmtLen(row.size) + '</td>'
    + '<td>' + ownerBadge(row.owner) + '</td>'
    + '</tr>';
}
function wxFlowTab(){
  const rows = wxFilterFlow(WX_FLOW, state.wxFlowKind);
  const counts = wxFlowCounts(WX_FLOW);
  return '<div class="wx-panel"><div class="wx-flow-wrap">'
    + '<div class="wx-flow-main">'
    + '<div class="wx-filters">' + WX_KINDS.map(k => '<button class="chip ' + (state.wxFlowKind === k ? 'on' : '') + '" data-act="wx-flow-kind" data-value="' + k + '">'
      + (k === 'all' ? '全部' : esc(k)) + ' <b>' + (counts[k] || 0) + '</b></button>').join('') + '</div>'
    + '<div class="wx-table-wrap"><table class="mini-table wx-flow-table">'
    + '<colgroup><col style="width:52px"><col style="width:92px"><col style="width:48px"><col style="width:62px"><col><col style="width:150px"><col style="width:66px"><col style="width:74px"><col style="width:64px"><col style="width:66px"></colgroup>'
    + '<thead><tr><th>序号</th><th>时间</th><th>方法</th><th>协议</th><th>主机</th><th>路径</th><th>类型</th><th>解密</th><th>大小</th><th>归属</th></tr></thead><tbody>'
    + (rows.length ? rows.map(wxFlowRow).join('') : '<tr><td colspan="10" class="wx-empty-cell">没有匹配的微信流量</td></tr>')
    + '</tbody></table></div></div>'
    + wxDecodeSidebar()
    + '</div></div>';
}
function wxDecodeSidebar(){
  const row = wxCurrentFlow();
  if (!row) return '<aside class="wx-decode"><div class="wx-empty">选择一条流量行查看解码</div></aside>';
  let body = '';
  if (row.kind === 'MMTLS'){
    body = '<div class="note-strip">MMTLS 已加密 · 仅元数据（协议设计，不破解、不 MITM）；不提供解密入口。</div>'
      + '<div class="wx-layers"><span class="wx-layer ok">MMTLS 密文帧 ✓</span><span class="wx-layer">仅头与长度</span></div>'
      + '<div class="wx-kv"><span>记录类型 <b>' + esc(row.method) + '</b></span><span>元数据长度 <b>' + fmtLen(row.size) + '</b></span></div>';
  } else if (row.decryptable){
    const layers = (row.layers || []).map(l => '<span class="wx-layer ' + (l[1] === 'ok' ? 'ok' : 'bad') + '" title="' + esc(l[2] || '') + '">' + esc(l[0]) + (l[1] === 'ok' ? ' ✓' : ' ✗') + '</span>').join('');
    let content = '';
    if (state.wxDecodeView === 'text') content = '<pre class="wx-code">' + esc(row.body || '') + '</pre>';
    else if (state.wxDecodeView === 'protobuf') content = '<pre class="wx-code">' + esc('message WxAppResponse {\n  int32 errcode = 1;   // 0\n  Data data = 2;\n  message Data {\n    repeated Order orders = 1;\n  }\n}\n// 原型示意：按 wire type 展开，仅显示字段与长度') + '</pre>';
    else if (state.wxDecodeView === 'xml') content = '<pre class="wx-code">' + esc('<xml>\n  <errcode>0</errcode>\n  <data>\n    <order id="20261219001" status="制作中" amount="18.00"/>\n  </data>\n</xml>') + '</pre>';
    else content = '<pre class="wx-code">' + esc(wxHexDump(row.body || '')) + '</pre>';
    body = '<div class="wx-layers">' + layers + '</div>'
      + '<div class="seg wx-seg">' + WX_DECODE_VIEWS.map(([k, l]) => '<button class="' + (state.wxDecodeView === k ? 'on' : '') + '" data-act="wx-decode-view" data-value="' + k + '">' + l + '</button>').join('') + '</div>'
      + content
      + '<div class="wx-kv"><span>密钥来源 <b>' + esc(row.keySource || 'NSS Key Log') + '</b>（只显示来源，不显示密钥内容）</span>'
      + '<span>关联小程序 <b>' + esc(row.appid || '—') + ' · ' + esc(row.version || '—') + '</b></span>'
      + '<span>页面路由 <b>' + esc(row.page || '—') + '</b></span></div>';
  } else {
    body = '<div class="note-strip">' + esc(row.reason || '未解密') + '</div>'
      + '<div class="wx-kv"><span>类型 <b>' + esc(row.kind) + '</b> · 协议 <b>' + esc(row.proto) + '</b></span>'
      + '<span>已解密 / 未解密原因见上；界面不显示密钥内容。</span></div>'
      + '<button class="btn" data-act="wx-keylog">' + ic('share', 12) + '加载 Key Log</button>';
  }
  return '<aside class="wx-decode" aria-label="解码侧栏">'
    + '<div class="wx-decode-head">解码侧栏 · #' + row.seq + ' ' + esc(row.host + row.path) + '</div>'
    + '<div class="wx-decode-body">' + body + '</div></aside>';
}

/* —— 页签 2：小程序包（发现 / 导入 / 解包 / 导出 / 删除 / 高级画像） —— */
function wxPkgRow(p){
  const sel = p.id === state.wxPkgId;
  let appidCell;
  if (p.appid) appidCell = '<span class="mono">' + esc(p.appid) + '</span>';
  else if (p.needAppId) appidCell = '<span class="wx-confirm"><input class="wx-inp' + (state.wxAppidErr ? ' err' : '') + '" data-act="wx-noop" data-focus="wx-appid" data-field="wx.appid" type="text" placeholder="wx + 16 位十六进制" value="' + esc(WX_FORM.appid) + '" aria-label="输入 V1MMWX 包 appid"><button class="btn" data-act="wx-appid-save" data-id="' + p.id + '">校验</button></span>';
  else appidCell = '<span class="meta">—</span>';
  let statusCell = wxStatusBadge(p);
  if (p.status === 'unpacking'){
    statusCell += ' <span class="meta">' + p.progress + '% · ' + esc(p.stage || '') + '</span>'
      + '<div class="wx-progress"><i style="width:' + p.progress + '%"></i></div>'
      + '<button class="btn" data-act="wx-unpack-cancel" data-id="' + p.id + '">取消</button>';
  }
  let noteCell = '<span class="meta">—</span>';
  if (p.status === 'failed') noteCell = '<span class="wx-badge bad">' + esc(p.error || 'WX-3002') + '</span> <span class="wx-err">' + esc(p.errorText || '解包失败') + '</span>';
  else if (p.status === 'unpacked' && p.profile === 'custom') noteCell = '<span class="wx-badge neutral">手动画像（' + esc(p.profileId || 'custom') + '）</span>';
  return '<tr class="wx-pkg-row ' + (sel ? 'on' : '') + '" data-act="wx-pkg-pick" data-id="' + p.id + '" aria-selected="' + sel + '">'
    + '<td><b>' + esc(p.name) + '</b></td>'
    + '<td>' + appidCell + '</td>'
    + '<td class="mono">' + esc(p.version) + '</td>'
    + '<td>' + wxFormatBadge(p.format) + '</td>'
    + '<td>' + esc(p.source) + '</td>'
    + '<td class="num">' + fmtSize(p.size) + '</td>'
    + '<td>' + statusCell + '</td>'
    + '<td class="mono">' + esc(p.time) + '</td>'
    + '<td>' + noteCell + '</td>'
    + '</tr>';
}
function wxPackagesTab(){
  const selPkg = wxCurrentPkg();
  return '<div class="wx-panel">'
    + '<div class="wx-toolbar">'
    + '<button class="btn" data-act="wx-discover">' + ic('search', 12) + '发现</button>'
    + '<button class="btn" data-act="wx-import-file">' + ic('plus', 12) + '导入文件</button>'
    + '<button class="btn" data-act="wx-import-dir">导入目录</button>'
    + '<button class="btn primary" data-act="wx-unpack">' + ic('play', 12) + '解包</button>'
    + '<button class="btn" data-act="wx-profile-open">高级：手动指定画像</button>'
    + '<button class="btn" data-act="wx-export">' + ic('share', 12) + '导出</button>'
    + '<button class="btn" data-act="wx-delete-open">删除</button>'
    + '<span class="sp"></span>'
    + '<span class="meta">选中：' + (selPkg ? esc(selPkg.name + ' ' + selPkg.version) : '—') + '</span>'
    + '</div>'
    + '<div class="wx-table-wrap"><table class="mini-table wx-pkg-table">'
    + '<colgroup><col style="width:96px"><col style="width:226px"><col style="width:52px"><col style="width:62px"><col style="width:62px"><col style="width:56px"><col style="width:164px"><col style="width:66px"><col style="width:176px"></colgroup>'
    + '<thead><tr><th>名称</th><th>appid</th><th>版本</th><th>格式</th><th>来源</th><th>大小</th><th>状态</th><th>时间</th><th>错误 / 备注</th></tr></thead><tbody>'
    + WX_PACKAGES.map(wxPkgRow).join('')
    + '</tbody></table></div>'
    + '<div class="dlg-note">解包在后台任务运行，可取消；失败清理半成品并显示 `WX-3002/3003/3004/3005` 建议；`V1MMWX` 缺 appid 时行内填写并校验 `^wx[0-9a-f]{16}$`；手动画像须先通过结构校验（W13），不绕过路径 / 配额拒绝。</div>'
    + '</div>';
}

/* —— 页签 3：源码（文件树 + 只读查看 + 清单 / 风险 + 跨版本对比） —— */
function wxFileTypeBadge(type){ return '<span class="wx-ftype ' + esc(type) + '">' + esc(String(type).toUpperCase()) + '</span>'; }
function wxSourceTab(){
  const pkg = wxCurrentPkg();
  if (!pkg || pkg.status !== 'unpacked'){
    return '<div class="wx-panel"><div class="wx-empty">' + ic('cube', 22)
      + '<b>' + (pkg ? esc(pkg.name + ' ' + pkg.version + ' 尚未解包') : '请选择小程序包') + '</b>'
      + '<span>已解包的包才能查看源码、清单、风险与跨版本对比</span>'
      + '<button class="btn primary" data-act="wx-tab" data-value="packages">去小程序包页签</button>'
      + '</div></div>';
  }
  const files = wxPkgFiles(pkg.id);
  const cur = wxCurrentFile(pkg.id);
  const unpacked = WX_PACKAGES.filter(p => p.status === 'unpacked');
  const toolbar = '<div class="wx-toolbar">'
    + unpacked.map(p => '<button class="chip ' + (p.id === pkg.id ? 'on' : '') + '" data-act="wx-pkg-pick" data-id="' + p.id + '">' + esc(p.name + ' ' + p.version) + (p.profile === 'custom' ? ' · 手动画像' : '') + '</button>').join('')
    + '<span class="sp"></span>'
    + '<div class="seg wx-seg">' + [['decoded', '解码后'], ['raw', '原文']].map(([v, l]) => '<button class="' + (state.wxSourceMode === v ? 'on' : '') + '" data-act="wx-source-mode" data-value="' + v + '">' + l + '</button>').join('') + '</div>'
    + '<button class="btn' + (state.wxCompareOpen ? ' primary' : '') + '" data-act="wx-compare-open">对比…</button>'
    + (state.wxCompareOpen ? '<button class="btn" data-act="wx-compare-close">关闭对比</button>' : '')
    + '<button class="btn" data-act="wx-export">' + ic('share', 12) + '导出</button>'
    + '</div>';
  const tree = '<div class="wx-tree" data-scroll="wx-tree">'
    + '<div class="wx-tree-cap">' + esc(pkg.name + ' ' + pkg.version) + ' · ' + files.length + ' 个文件</div>'
    + files.map(f => '<button class="wx-tree-item ' + (cur && f.path === cur.path ? 'on' : '') + '" data-act="wx-file-pick" data-path="' + esc(f.path) + '">'
      + wxFileTypeBadge(f.type) + '<span class="wx-tree-path" title="' + esc(f.path) + '">' + esc(f.path) + '</span></button>').join('')
    + '</div>';
  const viewer = wxViewer(cur);
  const panels = '<div class="wx-panels">' + wxInventoryPanel(pkg.id) + wxRisksPanel(pkg.id) + '</div>';
  return '<div class="wx-panel">' + toolbar
    + (state.wxCompareOpen ? wxCompareCard(pkg) : '')
    + '<div class="wx-src">' + tree + '<div class="wx-src-right">' + viewer + '</div></div>'
    + panels + '</div>';
}
function wxViewer(file){
  if (!file) return '<div class="wx-viewer"><div class="wx-empty">该包没有可查看的文件</div></div>';
  const text = wxFileText(file, state.wxSourceMode !== 'raw');
  const head = '<div class="wx-viewer-head">' + wxFileTypeBadge(file.type) + '<span class="path">' + esc(file.path) + '</span><span class="sp"></span>'
    + '<span class="meta">' + (file.lines || 0) + ' 行 · ' + fmtSize(file.size) + '</span>'
    + (text != null ? '<button class="btn" data-act="wx-copy" data-path="' + esc(file.path) + '">复制</button>' : '')
    + '</div>';
  if (text == null){
    return '<div class="wx-viewer">' + head + '<div class="wx-empty">二进制文件不渲染文本 · 仅显示大小与对比变化（' + fmtSize(file.size) + '）</div></div>';
  }
  const lines = text.split('\n');
  const shown = lines.slice(0, 200);
  return '<div class="wx-viewer">' + head
    + '<div class="wx-lines" data-scroll="wx-code">'
    + shown.map((ln, i) => '<div class="wx-line"><span class="no">' + (i + 1) + '</span><span class="tx">' + esc(ln === '' ? ' ' : ln) + '</span></div>').join('')
    + '</div>'
    + (lines.length > shown.length ? '<div class="dlg-note" style="padding:6px 10px;border-top:1px solid var(--tk-divider)">已截断，仅显示前 1 MB</div>' : '')
    + '<div class="dlg-note" style="padding:6px 10px;border-top:1px solid var(--tk-divider)">只读文本渲染：不执行脚本、不加载外部资源；' + (file.type === 'js' ? 'JS 默认「解码后」，可切「原文」。' : '按类型着色与格式化。') + '</div>'
    + '</div>';
}
function wxInventoryPanel(pkgId){
  const inv = WX_INVENTORY[pkgId] || { pages: [], components: [], subpackages: [], apis: [], domains: [] };
  const row = (label, arr) => '<div class="wx-kv-row"><b>' + label + '</b><div class="wx-list">'
    + (arr && arr.length ? arr.map(x => '<span class="wx-pill">' + esc(x) + '</span>').join('') : '<span class="meta">—</span>') + '</div></div>';
  return '<section class="panel-card"><h4>清单</h4>'
    + row('页面', inv.pages) + row('组件', inv.components) + row('分包', inv.subpackages) + row('API', inv.apis) + row('域名', inv.domains)
    + '</section>';
}
function wxRisksPanel(pkgId){
  const risks = WX_RISKS[pkgId] || [];
  return '<section class="panel-card"><h4>风险（静态扫描 · 不执行代码）</h4>'
    + (risks.length ? risks.map(r => '<button class="wx-risk" data-act="wx-risk-jump" data-file="' + esc(r.file) + '" data-line="' + r.line + '" title="' + esc(r.advice || '') + '">'
      + '<span class="wx-badge ' + (r.severity === 'warn' ? 'warn' : 'info') + '">' + esc(r.code) + '</span>'
      + '<span class="wx-risk-main"><b>' + esc(r.title) + '</b><span class="meta">' + esc(r.file) + ':' + r.line + '</span></span>'
      + '</button>').join('') : '<div class="wx-empty" style="padding:10px">未发现风险项</div>')
    + '</section>';
}
function wxCompareCard(pkg){
  const others = WX_PACKAGES.filter(p => p.id !== pkg.id);
  const unpacked = others.filter(p => p.status === 'unpacked');
  const other = unpacked.find(p => p.id === state.wxCompareWith) || unpacked[0] || null;
  let body = '';
  if (!other){
    body = '<div class="wx-empty" style="padding:14px">' + ic('cube', 20) + '<b>没有另一个已解包的包可对比</b><span>请先解包后再对比；未解包项置灰并提示</span></div>';
  } else {
    const diff = wxDiffFiles(wxPkgFiles(pkg.id), wxPkgFiles(other.id), state.wxIncludeUnchanged);
    const kindLabel = { added: '新增', removed: '删除', modified: '修改', unchanged: '未变' };
    const kindCls = { added: 'ok', removed: 'bad', modified: 'warn', unchanged: 'neutral' };
    const rows = diff.rows.map(r => '<tr class="wx-diff-row" data-act="wx-diff-jump" data-path="' + esc(r.path) + '">'
      + '<td class="mono" title="' + esc(r.path) + '">' + esc(r.path) + '</td>'
      + '<td>' + wxFileTypeBadge(r.type) + '</td>'
      + '<td>' + wxBadge(kindLabel[r.kind], kindCls[r.kind]) + '</td>'
      + '<td class="mono">' + (r.binary ? '—' : '<span class="wx-delta-add">+' + r.plus + '</span> / <span class="wx-delta-del">-' + r.minus + '</span>') + '</td>'
      + '<td class="num mono">' + (r.sizeDelta > 0 ? '+' : '') + fmtLen(Math.abs(r.sizeDelta)).replace(' B', '') + ' B' + (r.sizeDelta < 0 ? ' ↓' : r.sizeDelta > 0 ? ' ↑' : '') + '</td>'
      + '</tr>').join('');
    body = '<div class="wx-diff-sum">'
      + '<b>对比：</b>' + esc(pkg.name + ' ' + pkg.version) + ' → ' + esc(other.name + ' ' + other.version)
      + wxBadge('新增 ' + diff.counts.added, 'ok') + wxBadge('删除 ' + diff.counts.removed, 'bad')
      + wxBadge('修改 ' + diff.counts.modified, 'warn') + wxBadge('未变 ' + diff.counts.unchanged, 'neutral')
      + '<span class="meta">总大小变化 ' + (diff.sizeDelta > 0 ? '+' : '') + fmtSize(Math.abs(diff.sizeDelta)) + (diff.sizeDelta < 0 ? ' ↓' : diff.sizeDelta > 0 ? ' ↑' : '') + '</span>'
      + '<label class="chk"><input type="checkbox" data-act="wx-include-unchanged" ' + (state.wxIncludeUnchanged ? 'checked' : '') + '>显示未变文件</label>'
      + '</div>'
      + '<div class="wx-table-wrap wx-diff-table"><table class="mini-table">'
      + '<colgroup><col><col style="width:64px"><col style="width:64px"><col style="width:104px"><col style="width:96px"></colgroup>'
      + '<thead><tr><th>路径</th><th>类型</th><th>变更</th><th>行数增减</th><th>大小变化</th></tr></thead><tbody>'
      + (rows || '<tr><td colspan="5" class="wx-empty-cell">两个包内容一致</td></tr>')
      + '</tbody></table></div>'
      + (diff.truncated ? '<div class="dlg-note">差异项超过 500 条，仅显示前 500 条（Truncated）。</div>' : '')
      + '<div class="dlg-note">只读对比：不修改任何一侧；二进制文件只显示大小变化；点击差异项跳到对应文件。</div>';
  }
  return '<div class="wx-diff-card">'
    + '<div class="wx-diff-pick"><b>选择对比包：</b>'
    + others.map(p => p.status === 'unpacked'
      ? '<button class="chip ' + (other && p.id === other.id ? 'on' : '') + '" data-act="wx-compare-with" data-id="' + p.id + '">' + esc(p.name + ' ' + p.version) + '</button>'
      : '<button class="chip" disabled title="请先解包后再对比">' + esc(p.name + ' ' + p.version) + '（未解包）</button>').join('')
    + '</div>' + body + '</div>';
}

/* —— 页签 4：关联（appid / 版本 / 请求数 / 已关联 / 页面路由） —— */
function wxLinksTab(){
  const links = wxLinks(WX_FLOW, WX_PACKAGES);
  const rows = links.groups.map(g => '<tr class="wx-flow-row" data-act="wx-link-open" data-id="' + esc(g.pkgId || '') + '">'
    + '<td class="mono">' + esc(g.appid) + '</td>'
    + '<td class="mono">' + esc(g.version) + '</td>'
    + '<td>' + esc(g.name) + '</td>'
    + '<td class="num">' + g.requests + '</td>'
    + '<td class="num">' + g.linked + '</td>'
    + '<td>' + (g.routes.length ? g.routes.map(r => '<span class="wx-pill">' + esc(r) + '</span>').join(' ') : '<span class="meta">—</span>') + '</td>'
    + '</tr>').join('');
  return '<div class="wx-panel">'
    + '<div class="wx-toolbar">'
    + '<button class="btn primary" data-act="wx-link-run">' + ic('play', 12) + '关联本会话</button>'
    + '<span class="meta">已关联 ' + links.linked + ' / ' + links.total + ' 条小程序请求；未关联 ' + links.unlinked + ' 条（未解密 / 非小程序请求 / 未导入对应包）</span>'
    + '</div>'
    + '<div class="wx-table-wrap"><table class="mini-table">'
    + '<colgroup><col style="width:200px"><col style="width:66px"><col style="width:120px"><col style="width:70px"><col style="width:70px"><col></colgroup>'
    + '<thead><tr><th>appid</th><th>版本</th><th>小程序名</th><th>请求数</th><th>已关联</th><th>页面路由</th></tr></thead><tbody>'
    + (rows || '<tr><td colspan="6" class="wx-empty-cell">未发现可关联的小程序请求</td></tr>')
    + '</tbody></table></div>'
    + '<div class="dlg-note">未解密请求不入关联；点击 appid 跳到源码页签对应包。关联结果只读，来源于 `LinkWeChatTrafficToMiniProgramUseCase`。</div>'
    + '</div>';
}

/* —— 存储与清理（v3.12）：包数 / 产物 / 缓存 / 逐包删除（二次确认）/ 清缓存 / 保留策略 —— */
function wxStorageDialog(){
  const u = wxStorageUsage(WX_PACKAGES);
  const cells = [['包数', u.count + ' 个'], ['包体', fmtSize(u.pkgBytes)], ['产物', fmtSize(u.artifactBytes)], ['解码缓存', fmtSize(u.cacheBytes)], ['合计', fmtSize(u.totalBytes)]]
    .map(([k, v]) => '<div class="wx-usage-cell"><span>' + k + '</span><b>' + v + '</b></div>').join('');
  const list = WX_PACKAGES.length
    ? '<table class="mini-table"><colgroup><col><col style="width:66px"><col style="width:90px"><col style="width:90px"><col style="width:120px"></colgroup>'
      + '<thead><tr><th>包</th><th>版本</th><th>产物</th><th>缓存</th><th>操作</th></tr></thead><tbody>'
      + WX_PACKAGES.map(p => '<tr>'
        + '<td><b>' + esc(p.name) + '</b> <span class="meta">' + esc(p.format) + '</span></td>'
        + '<td class="mono">' + esc(p.version) + '</td>'
        + '<td class="num">' + fmtSize(p.artifactBytes) + '</td>'
        + '<td class="num">' + fmtSize(p.cacheBytes) + '</td>'
        + '<td>' + (state.wxConfirmDelete === p.id
          ? '<span class="wx-confirm"><span class="wx-err">不可恢复</span><button class="btn primary" data-act="wx-storage-del-confirm" data-id="' + p.id + '">确认删除</button><button class="btn" data-act="wx-storage-del-cancel">取消</button></span>'
          : '<button class="btn" data-act="wx-storage-del" data-id="' + p.id + '">删除</button>') + '</td>'
        + '</tr>').join('')
      + '</tbody></table>'
    : '<div class="wx-empty" style="padding:18px">' + ic('cube', 20) + '<b>暂无已存小程序包</b><span>缓存用量与「清空解码缓存」仍可用</span><button class="btn" data-act="wx-storage-goto-import">去导入</button></div>';
  return '<div class="modal-mask" data-act="wx-storage-close" style="z-index:21"></div>'
    + '<section class="dlg wide wx-storage-dlg" role="dialog" aria-modal="true" aria-label="小程序存储与清理">'
    + '<div class="dlg-head">小程序存储与清理<button class="icon-btn" data-act="wx-storage-close" aria-label="关闭">' + ic('x', 13) + '</button></div>'
    + '<div class="dlg-body">'
    + '<div class="wx-usage">' + cells + '</div>'
    + list
    + '<div class="wx-retention"><b>保留策略</b> 最大包数 <input class="inp wx-num" type="number" min="1" data-field="wx.retMax" value="' + esc(WX_FORM.retMax) + '" aria-label="最大包数">'
    + ' 最长保留天数 <input class="inp wx-num" type="number" min="1" data-field="wx.retDays" value="' + esc(WX_FORM.retDays) + '" aria-label="最长保留天数">'
    + ' 缓存上限（MB） <input class="inp wx-num" type="number" min="1" data-field="wx.retCacheMB" value="' + esc(WX_FORM.retCacheMB) + '" aria-label="缓存上限 MB">'
    + '<button class="btn" data-act="wx-retention-save">保存</button></div>'
    + '<div class="dlg-note">删除单包须二次确认：级联清理产物、关联与缓存，不可恢复；保留策略写入 `wx_settings.retention_v1`，重启后保持。</div>'
    + '</div>'
    + '<div class="dlg-foot"><button class="btn" data-act="wx-cache-clear">清空解码缓存</button><button class="btn primary" data-act="wx-storage-close">完成</button></div>'
    + '</section>';
}

/* —— 手动画像覆盖（v3.12）：字段级校验，失败不开始解密 —— */
function wxProfileDialog(){
  const errs = state.wxProfileErrors || [];
  const errHtml = errs.length
    ? '<div class="wx-profile-err">' + errs.map(e => '<div>· ' + esc(e.field) + '：' + esc(e.msg) + '</div>').join('') + '</div>'
    : (state.wxProfileOk ? '<div class="wx-profile-ok">画像校验通过：magic / headerLen / KDF 参数 / offset 自洽（W13）</div>' : '');
  return '<div class="modal-mask" data-act="wx-profile-close" style="z-index:21"></div>'
    + '<section class="dlg" role="dialog" aria-modal="true" aria-label="手动指定格式画像" style="width:470px">'
    + '<div class="dlg-head">高级：手动指定格式画像<button class="icon-btn" data-act="wx-profile-close" aria-label="关闭">' + ic('x', 13) + '</button></div>'
    + '<div class="dlg-body">'
    + '<div class="dlg-note">粘贴 `WxapkgFormatProfile`（JSON）。确认后先做字段级校验；校验失败不开始解密、无输出；覆盖画像不绕过路径 / 配额拒绝（W13），生效记 `WX-1004`（附 `override`）。</div>'
    + '<textarea class="inp wx-profile-text" data-field="wx.profile" rows="8" aria-label="画像 JSON" spellcheck="false">' + esc(WX_FORM.profile) + '</textarea>'
    + errHtml
    + '</div>'
    + '<div class="dlg-foot"><button class="btn" data-act="wx-profile-close">取消</button>'
    + '<button class="btn" data-act="wx-profile-validate">校验</button>'
    + '<button class="btn primary" data-act="wx-profile-apply">使用画像并解包</button></div>'
    + '</section>';
}

/* —— 门控页 —— */
function wxConsentPage(){
  return '<div class="wx-consent" role="dialog" aria-label="使用前确认">'
    + '<h3>使用前确认</h3>'
    + '<ul>'
    + '<li>仅用于自有或已获授权的微信 / 小程序目标；</li>'
    + '<li>全部解析在本机离线完成，不上传任何数据；</li>'
    + '<li>不破解 MMTLS、不绕过证书固定；TLS 仅在用户显式提供合法 Key Log 时解密；</li>'
    + '<li>只读解包：不重打包、不修改微信目录、不执行包内任何脚本。</li>'
    + '</ul>'
    + '<p class="dlg-note">同意后写入 consent_v1；可随时撤回授权，撤回即回到本页并清空视图缓存。未同意前不渲染任何环境 / 包 / 流量数据。</p>'
    + '<div class="wx-consent-foot"><button class="btn" data-act="wx-consent-cancel">取消</button><button class="btn primary" data-act="wx-consent-agree">同意并继续</button></div>'
    + '</div>';
}
function wxDisabledPage(){
  return '<div class="wx-empty" style="padding-top:48px">' + ic('cube', 24)
    + '<b>微信/小程序模块未启用</b><span>M23 NetLens.Modules.WeChat 未加载或被禁用（导航项隐藏；深链进入显示本占位说明）</span>'
    + '<button class="btn primary" data-act="wx-enable">启用模块</button></div>';
}

/* —— 桌面入口 —— */
function renderWechatDesktop(){
  const gate = wxGateState(state.wxModuleEnabled, state.wxConsent);
  if (gate === 'disabled') return '<div class="wx" data-scroll="wx">' + wxDisabledPage() + '</div>';
  if (gate === 'consent') return '<div class="wx" data-scroll="wx">' + wxConsentPage() + '</div>';
  let body;
  if (state.wxTab === 'packages') body = wxPackagesTab();
  else if (state.wxTab === 'source') body = wxSourceTab();
  else if (state.wxTab === 'links') body = wxLinksTab();
  else body = wxFlowTab();
  return '<div class="wx" data-scroll="wx">'
    + wxEnvBar()
    + '<div class="note-strip">微信自有流量为 MMTLS，仅显示元数据（不破解、不 MITM）；小程序 HTTPS 仅在加载合法 Key Log 时解密，界面不显示密钥内容。</div>'
    + wxTabsBar()
    + body
    + (state.wxStorageOpen ? wxStorageDialog() : '')
    + (state.wxProfileOpen ? wxProfileDialog() : '')
    + '</div>';
}

/* —— 移动端：只读子集（包列表 + 只读源码 / 清单；抓包/解包/导出禁用并说明） —— */
function renderWechatMobile(){
  const p = state.platform;
  const gate = wxGateState(state.wxModuleEnabled, state.wxConsent);
  const top = p === 'ios'
    ? '<div class="ios-bigtitle"><h1>微信与小程序</h1></div>'
    : '<header class="m-topbar"><div class="m-title">微信与小程序</div><div class="m-actions"><button class="m-iconbtn" data-act="wx-refresh" aria-label="刷新环境">' + ic('pulse', 19) + '</button></div></header>';
  if (gate === 'disabled') return top + '<div class="m-scroll" data-scroll="wxm"><div class="wx-m">' + wxDisabledPage() + '</div></div>';
  if (gate === 'consent') return top + '<div class="m-scroll" data-scroll="wxm"><div class="wx-m">' + wxConsentPage() + '</div></div>';
  const tab = state.wxTab === 'flow' ? 'packages' : state.wxTab;
  const tabs = '<div class="wx-m-tabs">' + [['packages', '包列表'], ['source', '源码/清单'], ['links', '关联']].map(([k, l]) =>
    '<button class="chip ' + (tab === k ? 'on' : '') + '" data-act="wx-tab" data-value="' + k + '">' + l + '</button>').join('') + '</div>';
  let body = '';
  if (tab === 'packages'){
    body = '<div class="wx-m-cards">' + WX_PACKAGES.map(pkg => '<button class="wx-m-card ' + (pkg.id === state.wxPkgId ? 'on' : '') + '" data-act="wx-pkg-pick" data-id="' + pkg.id + '">'
      + '<div class="wx-m-card-top"><b>' + esc(pkg.name) + '</b>' + wxStatusBadge(pkg) + '</div>'
      + '<div class="wx-m-sub"><span>' + esc(pkg.version) + '</span>' + wxFormatBadge(pkg.format) + '<span class="mono">' + fmtSize(pkg.size) + '</span></div>'
      + '<div class="wx-m-sub"><span class="mono">' + esc(pkg.appid || 'appid 未填（需桌面端填写）') + '</span></div>'
      + '</button>').join('') + '</div>';
  } else if (tab === 'source'){
    const pkg = wxCurrentPkg();
    if (!pkg || pkg.status !== 'unpacked'){
      body = '<div class="wx-empty">' + ic('cube', 20) + '<b>尚未解包</b><span>移动端只读：请先在桌面端解包，再在手机上查看源码与清单</span></div>';
    } else {
      const files = wxPkgFiles(pkg.id), cur = wxCurrentFile(pkg.id);
      body = '<div class="wx-m-files">' + files.map(f => '<button class="wx-tree-item ' + (cur && f.path === cur.path ? 'on' : '') + '" data-act="wx-file-pick" data-path="' + esc(f.path) + '">'
        + wxFileTypeBadge(f.type) + '<span class="wx-tree-path">' + esc(f.path) + '</span></button>').join('') + '</div>'
        + wxViewer(cur);
      const inv = WX_INVENTORY[pkg.id] || { pages: [], apis: [], domains: [] };
      body += '<div class="wx-m-card"><b>清单</b><div class="wx-list">' + (inv.pages || []).concat(inv.domains || []).map(x => '<span class="wx-pill">' + esc(x) + '</span>').join('') + '</div></div>';
    }
  } else {
    const links = wxLinks(WX_FLOW, WX_PACKAGES);
    body = '<div class="wx-m-cards">' + (links.groups.length ? links.groups.map(g => '<div class="wx-m-card">'
      + '<div class="wx-m-card-top"><b class="mono">' + esc(g.appid) + '</b><span class="meta">' + esc(g.version) + '</span></div>'
      + '<div class="wx-m-sub"><span>' + esc(g.name) + '</span><span>请求 ' + g.requests + ' · 已关联 ' + g.linked + '</span></div>'
      + '</div>').join('') : '<div class="wx-empty">未发现可关联的小程序请求</div>') + '</div>'
      + '<div class="m-note" style="padding:0 2px">未关联 ' + links.unlinked + ' 条：未解密 / 非小程序请求 / 未导入对应包。</div>';
  }
  return top + '<div class="m-scroll" data-scroll="wxm"><div class="wx-m">'
    + '<div class="wx-m-env"><span class="wx-chip on">微信 ' + esc(WX_ENV.version) + '</span><span class="wx-chip ok">' + ic('check', 10) + '已授权</span><span class="wx-chip neutral">MMTLS 仅元数据</span></div>'
    + tabs + body
    + '<div class="m-footnote">移动端只读子集：抓包 / 解包 / 导出 / 存储清理需在桌面端或连接远程 CoreHost（W5）；列表与源码只读渲染，不执行脚本。</div>'
    + '</div></div>';
}

/* —— 动作路由（由 actions.js doPanelAction 按 wx- 前缀转入） —— */
function wxAction(act, el){
  const v = el.dataset.value, id = el.dataset.id, path = el.dataset.path;
  switch (act){
    case 'wx-noop': return true;
    case 'wx-file-pick':
      if (path){ state.wxFile = path; render(); }
      return true;
    case 'wx-consent-agree':
      state.wxConsent = true;
      if (WX_TABS.every(t => t[0] !== state.wxTab)) state.wxTab = 'flow';
      render();
      toast('已同意并继续：授权写入 consent_v1，全部解析在本机离线完成');
      return true;
    case 'wx-consent-cancel':
      state.wxConsent = false; state.wxStorageOpen = false; state.wxProfileOpen = false;
      render();
      toast('已取消授权：停留在授权页，不显示任何包 / 流量数据');
      return true;
    case 'wx-enable':
      state.wxModuleEnabled = true; render();
      toast('已启用 M23 NetLens.Modules.WeChat（懒加载，≤240 KB）');
      return true;
    case 'wx-tab': {
      if (['flow', 'packages', 'source', 'links'].indexOf(v) < 0) return true;
      state.wxTab = v; state.wxStorageOpen = false; state.wxProfileOpen = false;
      render(); return true;
    }
    case 'wx-refresh':
      render();
      toast('已重新探测微信环境（' + WX_ENV.probeMs + ' ms）：版本 ' + WX_ENV.version + ' · 3 个角色 · 应用抓包 / TLS 解密 / MMTLS 仅元数据');
      return true;
    case 'wx-capture': {
      const pr = WX_PRESETS.find(x => x[0] === v) || WX_PRESETS[0];
      state.wxCapturePreset = pr[0]; state.wxTab = 'flow'; state.wxConsent = true;
      render();
      toast('已按预设「' + pr[1] + '」启动应用通道定向抓包（复用 §21，不新增通道）；微信自有流量为 MMTLS，仅显示元数据');
      return true;
    }
    case 'wx-flow-kind':
      state.wxFlowKind = v; render(); return true;
    case 'wx-flow-pick':
      state.wxFlowId = Number(id); state.wxDecodeView = 'text'; render(); return true;
    case 'wx-decode-view':
      state.wxDecodeView = v; render(); return true;
    case 'wx-keylog':
      render();
      toast('已打开 Key Log 文件选择器：仅用于匹配 TLS 会话密钥，界面不显示密钥内容（B5）');
      return true;
    case 'wx-pkg-pick': {
      const p = wxPkgById(id);
      if (!p) return true;
      state.wxPkgId = id; state.wxCompareOpen = false; state.wxConfirmDelete = null; state.wxAppidErr = false;
      if (p.status === 'unpacked'){
        const files = wxPkgFiles(id);
        if (!files.some(f => f.path === state.wxFile)) state.wxFile = files[0] ? files[0].path : null;
      }
      render(); return true;
    }
    case 'wx-discover':
      render(); toast('已发现本机小程序包：DevTools 调试包（wx0f1e2d3c4b5a6978，仅只读扫描微信目录）'); return true;
    case 'wx-import-file':
      render(); toast('导入文件：已加入「瑞幸咖啡 3.2.1」（V1MMWX，缺 appid 请在行内填写并校验）'); return true;
    case 'wx-import-dir':
      render(); toast('导入目录：仅扫描 *.wxapkg，不写回微信目录（只读，W5）'); return true;
    case 'wx-appid-save': {
      const p = wxPkgById(id);
      if (!p) return true;
      if (!wxValidAppId(WX_FORM.appid)){
        state.wxAppidErr = true; render();
        toast('appid 格式不符：须为 wx + 16 位十六进制（如 wx7f3a9c2e1b4d6a80）');
        return true;
      }
      p.appid = WX_FORM.appid; p.needAppId = false; state.wxAppidErr = false; render();
      toast('已写入 appid：可继续解包（V1MMWX 解密画像由 WxapkgFormatHandler 校验）');
      return true;
    }
    case 'wx-unpack': {
      const p = wxCurrentPkg();
      if (!p){ toast('请先选择一个小程序包'); return true; }
      if (p.status === 'unpacked'){ toast('「' + p.name + ' ' + p.version + '」已解包，可直接查看源码'); return true; }
      if (p.status === 'unpacking'){ toast('该包正在解包中（' + p.progress + '% · ' + p.stage + '）'); return true; }
      if (p.needAppId && !p.appid){ toast('V1MMWX 包缺少 appid：请先填写并校验 ^wx[0-9a-f]{16}$'); return true; }
      p.status = 'unpacking'; p.progress = 12; p.stage = '解密'; delete p.error; delete p.errorText;
      render();
      toast('开始解包「' + p.name + ' ' + p.version + '」：校验 → 解密 → 读取索引 → 解包 → 生成清单 → 扫描（可取消）');
      return true;
    }
    case 'wx-unpack-cancel': {
      const p = wxPkgById(id);
      if (p && p.status === 'unpacking'){
        p.status = 'discovered'; p.progress = 0; p.stage = '';
        render();
        toast('已取消解包：清理半成品，不保留不完整产物');
      }
      return true;
    }
    case 'wx-export':
      render();
      toast('导出解包产物：files/ + manifest.json + inventory.json + findings.json + README.txt（默认脱敏风险片段，附来源与授权声明）');
      return true;
    case 'wx-delete-open': {
      const p = wxCurrentPkg();
      if (!p){ toast('请先选择一个小程序包'); return true; }
      if (p.status === 'unpacking'){ toast('解包中不可删除：请先取消解包'); return true; }
      state.wxStorageOpen = true; state.wxConfirmDelete = p.id; render();
      return true;
    }
    case 'wx-profile-open':
      state.wxProfileOpen = true; state.wxProfileErrors = []; state.wxProfileOk = false; render(); return true;
    case 'wx-profile-close':
      state.wxProfileOpen = false; render(); return true;
    case 'wx-profile-validate': {
      const res = wxValidateProfile(WX_FORM.profile);
      state.wxProfileErrors = res.errors; state.wxProfileOk = res.ok; render();
      if (res.ok) toast('画像校验通过：magic / headerLen / KDF 参数 / offset 自洽（W13）');
      return true;
    }
    case 'wx-profile-apply': {
      const res = wxValidateProfile(WX_FORM.profile);
      if (!res.ok){
        state.wxProfileErrors = res.errors; state.wxProfileOk = false; render();
        toast('画像校验失败：不开始解密（字段级错误见对话框）');
        return true;
      }
      const p = wxCurrentPkg();
      if (p){
        if (p.status === 'unpacking'){ toast('解包中不可重复解包：请先取消'); return true; }
        p.profile = 'custom';
        p.profileId = 'custom-' + (res.profile.kdf === 'none' ? 'plain' : res.profile.kdf);
        p.status = 'unpacked';
        if (!WX_FILES[p.id]){
          WX_FILES[p.id] = WX_FILES.p5.map(f => Object.assign({}, f));
          WX_INVENTORY[p.id] = JSON.parse(JSON.stringify(WX_INVENTORY.p5));
          WX_RISKS[p.id] = [];
        }
        p.files = WX_FILES[p.id].length;
      }
      state.wxProfileOpen = false; state.wxProfileErrors = []; state.wxProfileOk = false;
      render();
      toast('已使用手动画像解包：包行显示「手动画像」徽标，生效记 WX-1004（附 override）；路径 / 配额拒绝仍生效');
      return true;
    }
    case 'wx-file-pick':
      if (path){ state.wxFile = path; render(); }
      return true;
    case 'wx-source-mode':
      state.wxSourceMode = v === 'raw' ? 'raw' : 'decoded'; render(); return true;
    case 'wx-copy': {
      const pkg = wxCurrentPkg(), file = wxCurrentFile(pkg && pkg.id);
      const text = file ? wxFileText(file, state.wxSourceMode !== 'raw') : null;
      if (text == null){ toast('没有可复制的文本'); return true; }
      if (typeof copyText === 'function') copyText(text, '已复制 ' + file.path + '（只读文本）');
      else toast('已复制文件内容（原型示意）');
      return true;
    }
    case 'wx-risk-jump':
      if (el.dataset.file){
        state.wxFile = el.dataset.file; state.wxSourceMode = 'decoded'; render();
        toast('已定位到 ' + el.dataset.file + ':' + el.dataset.line + '（风险项为静态提示，不定性）');
      }
      return true;
    case 'wx-compare-open':
      state.wxCompareOpen = true; render(); return true;
    case 'wx-compare-close':
      state.wxCompareOpen = false; render(); return true;
    case 'wx-compare-with':
      state.wxCompareWith = id; render(); return true;
    case 'wx-include-unchanged':
      state.wxIncludeUnchanged = !state.wxIncludeUnchanged; render(); return true;
    case 'wx-diff-jump':
      if (path){ state.wxFile = path; render(); toast('已跳转到文件：' + path); }
      return true;
    case 'wx-link-run': {
      const L = wxLinks(WX_FLOW, WX_PACKAGES);
      render();
      toast('已关联本会话：' + L.linked + ' 条已解密请求 → appid / 版本 / 页面；未关联 ' + L.unlinked + ' 条（未解密或非小程序请求）');
      return true;
    }
    case 'wx-link-open': {
      if (!id){ toast('该 appid 尚未导入对应包'); return true; }
      const p = wxPkgById(id);
      if (!p || p.status !== 'unpacked'){ toast('对应包尚未解包，请先到「小程序包」页签解包'); return true; }
      state.wxPkgId = id; state.wxTab = 'source'; state.wxCompareOpen = false;
      const files = wxPkgFiles(id);
      state.wxFile = files[0] ? files[0].path : null;
      render(); return true;
    }
    case 'wx-storage-open':
      state.wxStorageOpen = true; state.wxConfirmDelete = null; render(); return true;
    case 'wx-storage-close':
      state.wxStorageOpen = false; state.wxConfirmDelete = null; render(); return true;
    case 'wx-storage-goto-import':
      state.wxStorageOpen = false; state.wxTab = 'packages'; render();
      toast('去导入：导入文件 / 导入目录 / 发现本机小程序');
      return true;
    case 'wx-storage-del':
      state.wxConfirmDelete = id; render(); return true;
    case 'wx-storage-del-cancel':
      state.wxConfirmDelete = null; render(); return true;
    case 'wx-storage-del-confirm': {
      const removed = wxDeletePackage(id);
      state.wxConfirmDelete = null;
      if (removed){
        if (state.wxPkgId === removed.id){
          const first = WX_PACKAGES[0];
          state.wxPkgId = first ? first.id : null;
          state.wxFile = null;
          state.wxCompareOpen = false;
        }
        render();
        toast('已删除「' + removed.name + ' ' + removed.version + '」：级联清理产物、关联与缓存（不可恢复）');
      } else render();
      return true;
    }
    case 'wx-cache-clear':
      WX_PACKAGES.forEach(p => { p.cacheBytes = 0; });
      render();
      toast('已清空解码缓存：缓存用量归零，已解包产物与包体保留');
      return true;
    case 'wx-retention-save': {
      const r = { maxPackages: Number(WX_FORM.retMax), maxAgeDays: Number(WX_FORM.retDays), maxCacheBytes: Math.round(Number(WX_FORM.retCacheMB) * 1048576) };
      const res = wxApplyRetention(r);
      if (!res.ok){ render(); toast('保留策略保存失败：' + res.errors.join('；')); return true; }
      render();
      toast('保留策略已保存到 wx_settings.retention_v1（最大 ' + r.maxPackages + ' 个 / ' + r.maxAgeDays + ' 天 / 缓存 ' + WX_FORM.retCacheMB + ' MB）');
      return true;
    }
  }
  return false;
}

/* 深链参数（与 events.js initFromQuery 共用）：?page=wechat&wx=packages&pkg=p2&file=app.js */
function wxApplyQuery(q){
  const tab = q.get('wx');
  if (tab && ['flow', 'packages', 'source', 'links'].indexOf(tab) >= 0) state.wxTab = tab;
  const pkg = q.get('pkg');
  if (pkg && wxPkgById(pkg)){
    state.wxPkgId = pkg;
    const files = wxPkgFiles(pkg);
    if (files.length) state.wxFile = files[0].path;
  }
  const file = q.get('file');
  if (file && wxPkgFiles(state.wxPkgId).some(f => f.path === file)) state.wxFile = file;
}
