/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.23）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 上下文菜单：模型、命令路由、六端渲染
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function packetMenuItems(pkt){
  const isHttp = (pkt.proto === 'TLS 1.3' || pkt.proto === 'TLS 1.2') && pkt.app !== null;
  const isTls = pkt.proto === 'TLS 1.3' || pkt.proto === 'TLS 1.2';
  return [
    { id:'packet.open.detail', label:'查看详情', icon:'search', sc:'Enter' },
    { id:'packet.binary.open', label:'查看二进制与文本…', icon:'cube', sc:'Ctrl+Shift+B' },
    { id:'packet.bookmark.toggle', label:'添加书签', icon:'check', sc:'Ctrl+D' },
    { sep:true },
    { id:'packet.copy.summary', label:'复制包摘要', icon:'share', sc:'Ctrl+C' },
    { id:'packet.copy.hex', label:'复制字节（Hex）', icon:'cube', sc:'Ctrl+Shift+H' },
    { id:'packet.copy.text', label:'复制文本（ASCII/UTF-8）', icon:'menu' },
    { id:'packet.copy.carray', label:'复制为 C 数组', icon:'cube' },
    { id:'packet.copy.base64', label:'复制为 Base64', icon:'cube' },
    { id:'packet.copy.curl', label:'复制为 curl', icon:'share', enabled:isHttp, reason:'仅解码成功的 HTTP 请求可用' },
    { sep:true },
    { id:'packet.note.add', label:'添加备注…', icon:'plus', sc:'F2' },
    { id:'packet.knowledge.query', label:'在知识助手中查询', icon:'cube' },
    { id:'packet.trait.explain', label:'解读包特性', icon:'diag' },
    { id:'packet.analyze.ai', label:'AI 协助分析', icon:'pulse' },
    { id:'packet.modify.draft', label:'基于此包生成改包草案…', icon:'sliders' },
    { sep:true },
    { id:'packet.filter.app', label:'按应用筛选（' + appOf(pkt).name + '）', icon:'apps', enabled:!!pkt.app, reason:'该包未归属应用（Unknown）' },
    { id:'packet.filter.proto', label:'按协议筛选（' + pkt.proto + '）', icon:'sliders' },
    { id:'session.follow', label:'追踪所属流', icon:'pulse', sc:'Ctrl+Shift+F' },
    { sep:true },
    { id:'packet.export.selected', label:'导出所选包…', icon:'share' },
    { sep:true },
    { id:'acme.tls.chain', label:'查看 TLS 证书链（ACME 插件）', icon:'cube', owner:'acme.tls-tools', enabled:isTls, reason:'非 TLS 会话' },
    { id:'acme.tls.export-pem', label:'导出证书 PEM（ACME 插件）', icon:'share', owner:'acme.tls-tools', enabled:isTls, reason:'非 TLS 会话' }
  ];
}
function payloadMenuItems(pkt){
  return [
    { id:'payload.binary.open', label:'在字节查看器中查看选区…', icon:'cube' },
    { id:'payload.copy.hex', label:'复制选中 Hex（不带偏移）', icon:'cube', sc:'Ctrl+C' },
    { id:'payload.copy.hex.offsets', label:'复制选中 Hex（带偏移）', icon:'cube' },
    { id:'payload.copy.text', label:'复制选中文本', icon:'menu' },
    { id:'payload.copy.carray', label:'复制为 C 数组', icon:'cube' },
    { id:'payload.copy.base64', label:'复制为 Base64', icon:'cube' },
    { sep:true },
    { id:'payload.field.explain', label:'这段字节是什么？（字段帮助）', icon:'search', sc:'F1' },
    { id:'payload.note.add', label:'为选区添加备注…', icon:'plus' },
    { id:'payload.modify.draft', label:'用此选区生成改包草案…', icon:'sliders' },
    { id:'payload.find.next', label:'查找下一处相同字节', icon:'search', sc:'F3' }
  ];
}
function openMenu(pktId, kind, x, y, trigger){
  const pkt = PACKETS.find(p => p.seq === pktId);
  if (!pkt) return;
  const items = kind === 'payload' ? payloadMenuItems(pkt) : packetMenuItems(pkt);
  let idx = -1, first = -1;
  items.forEach(it => { if (!it.sep){ it._i = ++idx; if (first < 0 && it.enabled !== false) first = it._i; } });
  state.menu = { open:true, pktId:pktId, kind:kind || 'packet', x:x || 0, y:y || 0, trigger:trigger || 'SecondaryClick', items:items, hl: trigger === 'Keyboard' ? first : -1 };
  render();
  if (trigger === 'Keyboard'){
    const el = document.querySelector('#stage .ctx-menu .ctx-item.hl');
    if (el && el.focus) el.focus();
  }
}
function closeMenu(doRender){
  state.menu = { open:false, pktId:null, kind:'packet', x:0, y:0, trigger:'SecondaryClick', items:[], hl:-1 };
  if (doRender !== false) render();
}
/* v3.17：把包映射到快捷筛选维度（与 workPkts 的 HTTPS / WS / HTTP 判定保持一致） */
function filterProtoOf(p){
  const s = (p.proto + ' ' + p.stack + ' ' + p.url).toUpperCase();
  if (/WEBSOCKET|\bWSS?:\/\//.test(s)) return 'WS';
  if (/HTTPS|TLS|SSL/.test(s)) return 'HTTPS';
  if (/HTTP/.test(s)) return 'HTTP';
  if (/UDP|QUIC|MDNS|DNS/.test(s)) return 'UDP';
  if (/TCP|SSH/.test(s)) return 'TCP';
  return 'all';
}
function runMenuCommand(it){
  const m = state.menu, pkt = PACKETS.find(p => p.seq === m.pktId);
  if (!pkt){ closeMenu(); return; }
  if (it.owner && it.owner !== 'core'){
    if (it.enabled === false){ toast(it.reason || '插件项当前不可用'); return; }
    closeMenu();
    toast('插件命令：' + it.label + '（插件「acme.tls-tools」· Background 通道 ≤ 2s · 异常隔离）');
    return;
  }
  switch (it.id){
    case 'packet.open.detail': state.detailId = pkt.seq; state.detailOpen = true; closeMenu(); break;
    case 'packet.binary.open': closeMenu(); openBin(pkt.seq, 'raw'); break;
    case 'packet.bookmark.toggle':
      /* v3.17：真实切换书签并回写行内标记（列表序号后 ★） */
      pkt.bookmark = !pkt.bookmark;
      closeMenu(false); render();
      toast((pkt.bookmark ? '已添加书签 #' : '已移除书签 #') + pkt.seq + (pkt.bookmark ? '（列表序号后显示 ★）' : ''));
      break;
    case 'packet.copy.summary': copyText('#' + pkt.seq + ' ' + pkt.time + ' ' + appOf(pkt).name + ' ' + pkt.proto + ' ' + pkt.src + ' → ' + pkt.dst + ' ' + pkt.len + ' B', '已复制包摘要（原型示意）'); closeMenu(); break;
    case 'packet.copy.hex': copyPkt(pkt, 'hex'); closeMenu(); break;
    case 'packet.copy.text': copyPkt(pkt, 'text'); closeMenu(); break;
    case 'packet.copy.carray': copyPkt(pkt, 'carray'); closeMenu(); break;
    case 'packet.copy.base64': copyPkt(pkt, 'base64'); closeMenu(); break;
    case 'packet.copy.curl': {
      /* v3.17：复用工具箱的 curl 生成器（授权头脱敏，只复制不发请求） */
      const cmd = /^https?:\/\//.test(pkt.url) || (pkt.method && pkt.method !== '—') ? curlCommand(pkt) : '';
      if (!cmd){ toast('仅解码成功的 HTTP 请求可生成 curl'); closeMenu(); break; }
      copyText(cmd, '已复制 curl 命令（授权头已脱敏，不发起请求）');
      closeMenu();
      break;
    }
    case 'packet.note.add':
      /* v3.17：备注落在字节范围上，先打开字节视图再选中范围（§14.3 PacketNote） */
      closeMenu(false);
      openBin(pkt.seq, 'raw');
      toast('已在字节视图打开 #' + pkt.seq + '：选中范围后点「选区备注」即可添加备注（§14.3）');
      break;
    case 'packet.knowledge.query': closeMenu(); toast('原型示意：打开知识助手面板（§14.4，离线引用式回答）'); break;
    case 'packet.trait.explain': closeMenu(); toast('原型示意：包特性解读（离线知识库 · 带证据引用）'); break;
    case 'packet.analyze.ai': closeMenu(); toast('原型示意：AI 协助分析（§12；不可用时降级离线）'); break;
    case 'packet.modify.draft': {
      /* v3.17：按当前通道打开对应改包面板（仅草案，不执行） */
      const panel = state.captureMode === 'web' ? 'webrewrite' : state.captureMode === 'app' ? 'modifier' : 'editpkt';
      closeMenu(false);
      openPanel(panel);                       /* v3.23：改包面板内容多 → 按承载面规则以弹窗打开 */
      toast('已打开改包面板（#' + pkt.seq + ' 草案 · 仍需校验 / 预览 / 确认，默认不执行）');
      break;
    }
    case 'packet.filter.app': {
      /* v3.17：真筛：写入 filter.app（同一条再点取消），与其它筛选维度叠加 */
      const id = pkt.app || 'unknown';
      const on = state.filter.app === id;
      state.filter.app = on ? 'all' : id;
      closeMenu(false); render();
      toast(on ? '已取消应用筛选（恢复显示全部应用）' : '已按应用筛选：' + appOf(pkt).name + '（再右键该包可取消）');
      break;
    }
    case 'packet.filter.proto': {
      const f = filterProtoOf(pkt);
      const on = state.filter.proto === f;
      state.filter.proto = on ? 'all' : f;
      closeMenu(false); render();
      toast(on ? '已取消协议筛选' : '已按协议筛选：' + (f === 'all' ? pkt.proto + '（无对应筛选项，保持全部）' : f));
      break;
    }
    case 'session.follow': {
      /* v3.17：网卡通道打开「追踪流」面板；应用 / Web 通道暂无流视图，明确说明 */
      closeMenu(false);
      if (state.captureMode !== 'nic'){ render(); toast('追踪流属于网卡通道：请切换到网卡工作台后使用'); break; }
      openPanel('follow');                    /* v3.23：追踪流是长文本视图 → 弹窗（客户端为独立窗口） */
      toast('已打开「追踪流」：' + pkt.proto + ' #' + pkt.seq);
      break;
    }
    case 'packet.export.selected':
      /* v3.17：导出该包为单条 HAR（本地生成，仅元数据） */
      closeMenu(false);
      downloadText('netlens-pkt-' + pkt.seq + '.har', harOf([pkt]), 'application/json');
      render();
      break;
    case 'payload.binary.open': closeMenu(); openBin(pkt.seq, state.binv.source || 'raw', true); break;
    case 'payload.copy.hex': copySel('hex'); break;
    case 'payload.copy.hex.offsets': copySel('hexoffsets'); break;
    case 'payload.copy.text': copySel('text'); break;
    case 'payload.copy.carray': copySel('carray'); break;
    case 'payload.copy.base64': copySel('base64'); break;
    case 'payload.field.explain': closeMenu(); toast('原型示意：知识助手字段帮助（按分区/字段偏移定位，带引用）'); break;
    case 'payload.note.add': {
      closeMenu(false);
      if (state.binv.open) addNoteStart();
      else { render(); toast('请先打开二进制与文本视图并选择字节/字符，再添加选区备注'); }
      break;
    }
    case 'payload.modify.draft': {
      /* v3.17：与包级草案一致，按通道打开改包面板（选区作为 ReplaceRange 预填） */
      const panel = state.captureMode === 'web' ? 'webrewrite' : state.captureMode === 'app' ? 'modifier' : 'editpkt';
      closeMenu(false);
      openPanel(panel);                       /* v3.23：同上，按承载面以弹窗打开 */
      toast('已打开改包面板：用当前选区预填 ReplaceRange（§13.4 · 仍需校验 / 预览 / 确认）');
      break;
    }
    case 'payload.find.next': closeMenu(false); findNextFromSelection(); break;
    default: closeMenu(); break;
  }
}

/* ---------- 菜单渲染（桌面：平台样式弹层；移动：底部动作表） ---------- */
function shortcutText(sc){
  if (!sc) return '';
  if (state.platform === 'macos') return sc.replace('Ctrl', '⌘').replace('Shift', '⇧');
  return sc;
}
function renderContextMenuDesktop(){
  const m = state.menu;
  if (!m.open || m.pktId == null) return '';
  const pkt = PACKETS.find(p => p.seq === m.pktId);
  if (!pkt) return '';
  const items = m.items || [];
  const cls = state.platform === 'windows' ? 'win' : (state.platform === 'linux' ? 'linux' : 'mac');
  const x = Math.max(8, Math.min(m.x, 1080 - 340));
  const y = Math.max(8, Math.min(m.y, 706 - 220));   /* 至少露出约 220px，超出由菜单内部滚动 */
  let html = '', seenPlugin = false, idx = -1;
  for (let i = 0; i < items.length; i++){
    const it = items[i];
    if (it.sep){ html += '<div class="ctx-sep" role="separator"></div>'; continue; }
    idx = it._i;
    if (it.owner && it.owner !== 'core' && !seenPlugin){
      seenPlugin = true;
      html += '<div class="ctx-group">插件 · acme.tls-tools（Plugin 分区）</div>';
    }
    const dis = it.enabled === false;
    html += '<button class="ctx-item' + (dis ? ' dis' : '') + (it.danger ? ' danger' : '') + (m.hl === idx ? ' hl' : '') + '" role="menuitem" data-act="ctx-item" data-idx="' + idx + '"'
      + (dis ? ' disabled aria-disabled="true"' : '') + ' title="' + esc(dis ? (it.reason || '当前不可用') : it.label) + '">'
      + '<span class="ci-ico">' + ic(it.icon || 'chevron', 13) + '</span>'
      + '<span class="ci-label">' + esc(it.label) + '</span>'
      + (dis ? '<span class="ci-why">' + esc(it.reason || '不可用') + '</span>' : (it.sc ? '<span class="ci-sc">' + esc(shortcutText(it.sc)) + '</span>' : ''))
      + '</button>';
  }
  return '<div class="ctx-mask" data-act="ctx-close"></div>'
    + '<div class="ctx-menu ' + cls + '" style="left:' + x + 'px;top:' + y + 'px;--ctx-top:' + y + 'px" role="menu" aria-label="包 #' + pkt.seq + ' 上下文菜单">' + html + '</div>';
}
function renderContextMenuMobile(){
  const m = state.menu;
  if (!m.open || m.pktId == null) return '';
  const pkt = PACKETS.find(p => p.seq === m.pktId);
  if (!pkt) return '';
  const items = m.items || [];
  let html = '', seenPlugin = false, idx = -1;
  for (let i = 0; i < items.length; i++){
    const it = items[i];
    if (it.sep){ html += '<div class="ctx-m-sep"></div>'; continue; }
    idx = it._i;
    if (it.owner && it.owner !== 'core' && !seenPlugin){
      seenPlugin = true;
      html += '<div class="ctx-m-group">插件 · acme.tls-tools</div>';
    }
    const dis = it.enabled === false;
    html += '<button class="ctx-m-item' + (dis ? ' dis' : '') + (it.danger ? ' danger' : '') + '" role="menuitem" data-act="ctx-item" data-idx="' + idx + '"' + (dis ? ' disabled aria-disabled="true"' : '') + '>'
      + '<span class="cm-ico">' + ic(it.icon || 'chevron', 19) + '</span>'
      + '<span class="cm-txt"><span class="cm-label">' + esc(it.label) + '</span>' + (dis ? '<span class="cm-why">' + esc(it.reason || '当前不可用') + '</span>' : '') + '</span>'
      + '</button>';
  }
  return '<div class="ctx-scrim-m" data-act="ctx-close"></div>'
    + '<section class="ctx-sheet" role="dialog" aria-modal="true" aria-label="包 #' + pkt.seq + ' 操作菜单">'
    + '<div class="grabber"></div>'
    + '<div class="ctx-sheet-head"><span class="ctx-th-title">包 #' + pkt.seq + ' · ' + esc(pkt.proto) + '</span><span class="ctx-th-sub">' + esc(appOf(pkt).name) + ' · ' + fmtLen(pkt.len) + ' · 长按触发（LongPress 500ms）</span></div>'
    + '<div class="ctx-sheet-list">' + html + '</div>'
    + '<button class="ctx-cancel" data-act="ctx-close">取消</button>'
    + '</section>';
}

/* ---------- 二进制/文本查看器：打开/关闭/切换来源 ---------- */
