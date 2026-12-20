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
    case 'packet.bookmark.toggle': closeMenu(); toast('原型示意：已切换书签 #' + pkt.seq); break;
    case 'packet.copy.summary': copyText('#' + pkt.seq + ' ' + pkt.time + ' ' + appOf(pkt).name + ' ' + pkt.proto + ' ' + pkt.src + ' → ' + pkt.dst + ' ' + pkt.len + ' B', '已复制包摘要（原型示意）'); closeMenu(); break;
    case 'packet.copy.hex': copyPkt(pkt, 'hex'); closeMenu(); break;
    case 'packet.copy.text': copyPkt(pkt, 'text'); closeMenu(); break;
    case 'packet.copy.carray': copyPkt(pkt, 'carray'); closeMenu(); break;
    case 'packet.copy.base64': copyPkt(pkt, 'base64'); closeMenu(); break;
    case 'packet.copy.curl': toast('已复制 curl 命令（原型示意）'); closeMenu(); break;
    case 'packet.note.add': closeMenu(); toast('原型示意：打开备注编辑器（§14.3 PacketNote）'); break;
    case 'packet.knowledge.query': closeMenu(); toast('原型示意：打开知识助手面板（§14.4，离线引用式回答）'); break;
    case 'packet.trait.explain': closeMenu(); toast('原型示意：包特性解读（离线知识库 · 带证据引用）'); break;
    case 'packet.analyze.ai': closeMenu(); toast('原型示意：AI 协助分析（§12；不可用时降级离线）'); break;
    case 'packet.modify.draft': closeMenu(); toast('原型示意：打开改包工作台并预填草案（§13，仅草案不执行）'); break;
    case 'packet.filter.app': closeMenu(); toast('已按应用筛选：' + appOf(pkt).name + '（原型示意）'); break;
    case 'packet.filter.proto': closeMenu(); toast('已按协议筛选：' + pkt.proto + '（原型示意）'); break;
    case 'session.follow': closeMenu(); toast('原型示意：追踪所属流（FlowStreamViewModel）'); break;
    case 'packet.export.selected': closeMenu(); toast('原型示意：导出所选包（ExportDataUseCase）'); break;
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
    case 'payload.modify.draft': closeMenu(); toast('原型示意：用选区预填改包草案 ReplaceRange（§13.4，仍需校验/预览/确认）'); break;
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
