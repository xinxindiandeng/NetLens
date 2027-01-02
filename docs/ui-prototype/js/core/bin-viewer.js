/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 二进制/文本查看器：打开/关闭/工具栏/移动端
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function openBin(pktId, source, keepSelection){
  const pkt = PACKETS.find(p => p.seq === pktId);
  if (!pkt) return;
  const desk = META[state.platform].desktop;
  const keepReveal = state.revealDecrypted;
  state.menu = { open:false, pktId:null, kind:'packet', x:0, y:0, trigger:'SecondaryClick', items:[], hl:-1 };
  state.binv = {
    open:true, pktId:pktId, source: source || 'raw',
    bytesPerRow: desk ? 16 : 8, upper:false, spaced:true, offsetBase:16, encoding:'auto', showRegions:true,
    selStart:null, selEnd:null, anchor:null,
    find:{ open:false, query:'', mode:'auto', hits:[], idx:-1, error:'', pattern:'' },
    notes:[], noteDraft:null
  };
  /* 若来源需明文显示但未开启，则回退原始帧（不伪造数据） */
  const srcList = buildSources(pkt);
  const want = srcList.find(x => x.key === state.binv.source);
  if (!want || !want.available){
    state.binv.source = 'raw';
    if (want && want.requiresReveal && !keepReveal) toast('“' + (source || '') + '”来源需先开启“明文显示”，已回退原始帧');
  }
  state.binv.notes = notesFor(pktId, state.binv.source);
  render();
  if (keepSelection) toast('已在字节查看器中定位选区（原型示意）');
}
function closeBin(){
  state.binv.open = false; state.binv.pktId = null; state.binv.selStart = state.binv.selEnd = state.binv.anchor = null;
  render();
}

function renderFindBar(view, mobile){
  const f = state.binv.find;
  if (!f.open) return '';
  const modeBtn = (m, label) => '<button class="' + (f.mode === m ? 'on' : '') + '" data-act="bin-find-mode" data-mode="' + m + '" aria-pressed="' + (f.mode === m) + '">' + label + '</button>';
  const count = f.error
    ? '<span class="find-count err" title="' + esc(f.error) + '">' + esc(f.error) + '</span>'
    : '<span class="find-count">' + (f.hits && f.hits.length ? (f.idx + 1) + '/' + f.hits.length : (f.query && f.query.trim() ? '0 结果' : '')) + '</span>';
  return '<div class="binv-find' + (mobile ? ' m-find' : '') + '" role="search" aria-label="在字节视图中查找">'
    + '<input type="search" data-role="bin-find" value="' + esc(f.query || '') + '" placeholder="查找 Hex（45 00 7f）或文本…" aria-label="查找字节或文本" spellcheck="false" autocomplete="off">'
    + '<div class="find-mode" role="group" aria-label="查找模式">' + modeBtn('auto', '自动') + modeBtn('hex', 'Hex') + modeBtn('text', '文本') + '</div>'
    + count
    + '<button class="find-btn" data-act="bin-find-prev" title="上一处（Shift+Enter / Shift+F3）" aria-label="上一处">↑</button>'
    + '<button class="find-btn" data-act="bin-find-next" title="下一处（Enter / F3）" aria-label="下一处">↓</button>'
    + '<button class="find-btn" data-act="bin-find-close" title="关闭查找（Esc）" aria-label="关闭查找">×</button>'
    + '</div>';
}
function renderNoteArea(view, mobile){
  const b = state.binv, notes = b.notes || [], d = b.noteDraft;
  let html = '';
  if (notes.length){
    html += '<div class="binv-notes" aria-label="选区备注">' + notes.map((n, i) =>
      '<button class="note-chip" data-act="bin-note-jump" data-idx="' + i + '" title="点击定位并选中该选区"><b>备注</b><span>0x' + hexDigits(n.start, 4) + '–0x' + hexDigits(n.start + n.len - 1, 4) + ' · ' + esc(n.text) + '</span></button>'
    ).join('') + '</div>';
  }
  if (d){
    html += '<div class="note-edit' + (mobile ? ' m-note-edit' : '') + '">'
      + '<span class="ne-info">选区 0x' + hexDigits(d.start, 4) + '–0x' + hexDigits(d.start + d.len - 1, 4) + '（' + d.len + ' B）</span>'
      + '<input type="text" data-role="bin-note-input" value="' + esc(d.text || '') + '" placeholder="输入备注（绑定该字节选区，Hex/文本共用锚点）" aria-label="选区备注内容" maxlength="200">'
      + '<button class="find-btn" data-act="bin-note-save">保存</button>'
      + '<button class="find-btn" data-act="bin-note-cancel">取消</button>'
      + '</div>';
  }
  return html;
}
function renderBinFooterDesktop(view){
  const b = state.binv;
  const regions = b.showRegions ? regionsOf(view.pkt, view.src, view.data.length) : [];
  const note = (view.src.note || '') + (view.fallback ? ' · 编码回退：' + view.eff : '');
  return '<div class="binv-foot">'
    + renderNoteArea(view, false)
    + '<div class="binv-selrow"><span class="binv-selinfo" id="binSelInfo">' + esc(selInfoText()) + '</span>'
      + '<button class="bin-btn" data-act="bin-note-add" title="为当前选区添加备注（Hex/文本选区共用同一 ByteRange 锚点）">' + ic('plus', 12) + '添加选区备注</button>'
      + '<span class="binv-note" title="' + esc(note) + '">' + esc(note) + '</span></div>'
    + '<div class="binv-legend">' + legendHtml(regions) + '</div>'
    + '</div>';
}
function renderBinToolbarDesktop(view){
  const b = state.binv;
  const srcOpts = view.sources.map(s => '<option value="' + s.key + '"' + (s.key === view.src.key ? ' selected' : '') + (s.available ? '' : ' disabled') + '>' + esc(s.label) + (s.available ? '' : '（' + esc(s.reason || '不可用') + '）') + '</option>').join('');
  const encOpts = [['auto','Auto（UTF-8 失败→Latin-1）'],['utf8','UTF-8'],['ascii','ASCII'],['latin1','Latin-1']].map(p => '<option value="' + p[0] + '"' + (b.encoding === p[0] ? ' selected' : '') + '>' + p[1] + '</option>').join('');
  const bprBtns = [8,16,32].map(n => '<button class="seg-btn' + (b.bytesPerRow === n ? ' on' : '') + '" data-act="bin-set" data-key="bpr" data-value="' + n + '" aria-pressed="' + (b.bytesPerRow === n) + '">' + n + '</button>').join('');
  return '<div class="binv-tools">'
    + '<label class="bin-sel"><span>来源</span><select data-role="bin-source" aria-label="字节来源">' + srcOpts + '</select></label>'
    + '<div class="bin-sel"><span>每行</span><div class="seg-mini">' + bprBtns + '</div></div>'
    + '<button class="bin-tgl' + (b.upper ? ' on' : '') + '" data-act="bin-set" data-key="upper" aria-pressed="' + b.upper + '">Hex ' + (b.upper ? '大写' : '小写') + '</button>'
    + '<button class="bin-tgl' + (b.spaced !== false ? ' on' : '') + '" data-act="bin-set" data-key="spaced" aria-pressed="' + (b.spaced !== false) + '" title="每字节 2 位十六进制 + 1 个空格；关闭为紧凑排列">格式化 · 2 位+空格</button>'
    + '<button class="bin-tgl' + (b.offsetBase === 10 ? ' on' : '') + '" data-act="bin-set" data-key="offsetBase">偏移：' + (b.offsetBase === 10 ? '十进制' : '十六进制') + '</button>'
    + '<label class="bin-sel"><span>编码</span><select data-role="bin-encoding" aria-label="文本编码">' + encOpts + '</select></label>'
    + '<button class="bin-tgl' + (b.showRegions ? ' on' : '') + '" data-act="bin-set" data-key="regions" aria-pressed="' + b.showRegions + '">分区色带</button>'
    + '<button class="bin-tgl' + (state.revealDecrypted ? ' on' : '') + '" data-act="bin-set" data-key="reveal" aria-pressed="' + state.revealDecrypted + '" title="显示解密后的应用层明文（默认关闭；不写日志/诊断包）">明文显示</button>'
    + '<button class="bin-tgl' + (b.find.open ? ' on' : '') + '" data-act="bin-find-open" aria-pressed="' + b.find.open + '" title="查找字节或文本（Ctrl+F / ⌘F）">查找</button>'
    + '<span class="bin-spacer"></span>'
    + '<button class="bin-btn" data-act="bin-copy" data-fmt="hex">' + ic('cube', 12) + '复制 Hex</button>'
    + '<button class="bin-btn" data-act="bin-copy" data-fmt="text">复制文本</button>'
    + '<button class="bin-btn" data-act="bin-save">' + ic('share', 12) + '保存 .bin</button>'
    + '</div>';
}
function renderBinaryViewerDesktop(){
  const b = state.binv;
  if (!b.open || b.pktId == null) return '';
  const pkt = PACKETS.find(p => p.seq === b.pktId);
  if (!pkt) return '';
  const view = resolveView(pkt);
  recomputeFind(view);
  return '<div class="binv-mask" data-act="bin-close"></div>'
    + '<section class="binv" role="dialog" aria-modal="true" aria-label="包 #' + pkt.seq + ' 二进制与文本">'
    + '<div class="binv-head"><span class="binv-ico">' + ic('cube', 15) + '</span>'
      + '<div class="binv-title"><b>包 #' + pkt.seq + ' · ' + esc(pkt.proto) + ' · ' + fmtLen(view.data.length) + '</b>'
      + '<span>' + esc(appOf(pkt).name) + ' · ' + esc(pkt.src) + ' → ' + esc(pkt.dst) + ' · 来源：' + esc(view.src.label) + ' · 总长 ' + view.data.length + ' B</span></div>'
      + '<button class="icon-btn" data-act="bin-close" aria-label="关闭">' + ic('x', 14) + '</button></div>'
    + renderBinToolbarDesktop(view)
    + renderFindBar(view, false)
    + '<div class="binv-pane" data-scroll="hexpane" role="grid" aria-label="十六进制与文本对照">' + renderHexTable(view, false) + '</div>'
    + renderBinFooterDesktop(view)
    + '</section>';
}
function renderBinOptsMobile(view){
  const b = state.binv;
  const srcOpts = view.sources.map(s => '<option value="' + s.key + '"' + (s.key === view.src.key ? ' selected' : '') + (s.available ? '' : ' disabled') + '>' + esc(s.label) + (s.available ? '' : '（' + esc(s.reason || '不可用') + '）') + '</option>').join('');
  const encOpts = [['auto','Auto 编码'],['utf8','UTF-8'],['ascii','ASCII'],['latin1','Latin-1']].map(p => '<option value="' + p[0] + '"' + (b.encoding === p[0] ? ' selected' : '') + '>' + p[1] + '</option>').join('');
  return '<div class="bin-m-opts">'
    + '<select class="m-pill-sel" data-role="bin-source" aria-label="字节来源">' + srcOpts + '</select>'
    + '<button class="m-opt' + (b.bytesPerRow === 8 ? ' on' : '') + '" data-act="bin-set" data-key="bpr" data-value="8">8 B/行</button>'
    + '<button class="m-opt' + (b.bytesPerRow === 16 ? ' on' : '') + '" data-act="bin-set" data-key="bpr" data-value="16">16 B/行</button>'
    + '<button class="m-opt' + (b.upper ? ' on' : '') + '" data-act="bin-set" data-key="upper">' + (b.upper ? 'ABC' : 'abc') + '</button>'
    + '<button class="m-opt' + (b.spaced !== false ? ' on' : '') + '" data-act="bin-set" data-key="spaced">' + (b.spaced !== false ? '2位+空格' : '紧凑') + '</button>'
    + '<select class="m-pill-sel" data-role="bin-encoding" aria-label="文本编码">' + encOpts + '</select>'
    + '<button class="m-opt' + (b.showRegions ? ' on' : '') + '" data-act="bin-set" data-key="regions">分区</button>'
    + '<button class="m-opt' + (b.find.open ? ' on' : '') + '" data-act="bin-find-open">查找</button>'
    + '<button class="m-opt' + (state.revealDecrypted ? ' on' : '') + '" data-act="bin-set" data-key="reveal">' + (state.revealDecrypted ? '明文 ✓' : '明文') + '</button>'
    + '</div>';
}
function renderBinaryViewerMobile(){
  const b = state.binv;
  if (!b.open || b.pktId == null) return '';
  const pkt = PACKETS.find(p => p.seq === b.pktId);
  if (!pkt) return '';
  const view = resolveView(pkt);
  recomputeFind(view);
  const regions = b.showRegions ? regionsOf(pkt, view.src, view.data.length) : [];
  const note = (view.src.note || '') + (view.fallback ? ' · 编码回退：' + view.eff : '');
  return '<div class="m-binv-wrap" role="dialog" aria-modal="true" aria-label="包 #' + pkt.seq + ' 二进制与文本">'
    + '<div class="m-binv-head">'
      + '<button class="m-iconbtn" data-act="bin-close" aria-label="返回">' + ic('chevron', 20) + '</button>'
      + '<div class="m-binv-title"><b>包 #' + pkt.seq + '</b><span>' + esc(pkt.proto) + ' · ' + fmtLen(view.data.length) + ' · ' + esc(view.src.label) + '</span></div>'
      + '<button class="m-iconbtn" data-act="bin-save" aria-label="保存 .bin">' + ic('share', 19) + '</button>'
    + '</div>'
    + renderBinOptsMobile(view)
    + renderFindBar(view, true)
    + '<div class="m-binv-pane" data-scroll="hexpane" role="grid" aria-label="十六进制与文本对照">' + renderHexTable(view, true) + '</div>'
    + '<div class="m-binv-foot">'
      + renderNoteArea(view, true)
      + '<div class="m-binv-note">' + esc(note) + '</div>'
      + '<div class="m-binv-sel" id="mBinSelInfo">' + esc(selInfoText()) + '</div>'
      + (regions.length && b.showRegions ? '<div class="binv-legend">' + legendHtml(regions) + '</div>' : '')
      + '<div class="m-binv-actions">'
        + '<button class="m-chip-btn" data-act="bin-copy" data-fmt="hex">复制 Hex</button>'
        + '<button class="m-chip-btn" data-act="bin-copy" data-fmt="text">复制文本</button>'
        + '<button class="m-chip-btn" data-act="bin-note-add">添加备注</button>'
        + '<button class="m-chip-btn" data-act="bin-query">知识查询</button>'
        + '<button class="m-chip-btn" data-act="bin-draft">改包草案</button>'
        + '<button class="m-chip-btn strong" data-act="bin-sel-action">选区操作 ⋯</button>'
      + '</div>'
    + '</div>'
    + '</div>';
}
