/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 包字节模型：布局推断、协议分区、Hex 表、查找、选区备注、复制
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
const BYTE_CACHE = {};
const TEXT_ENC = new TextEncoder();

function mulberry32(a){
  return function(){
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
function ipv4Of(addr){ return String(addr).split(':')[0].split('.').map(Number); }
function portOf(addr){ const m = String(addr).match(/:(\d+)$/); return m ? Number(m[1]) : 0; }
function hexDigits(n, width){ return Number(n).toString(16).toUpperCase().padStart(width || 4, '0'); }
function layoutOf(pkt){
  const udp = pkt.stack.indexOf('UDP') >= 0;
  const enc = pkt.proto === 'TLS 1.2' || pkt.proto === 'TLS 1.3' || pkt.proto === 'QUIC' || pkt.proto === 'SSH';
  return { udp: udp, enc: enc, ipHdr: 20, trHdr: udp ? 8 : 20 };
}

/* 按包生成 5 种来源中的原始字节：原始帧 / 传输载荷 / 重组流 / 解密明文（无密钥来源为 null） */
function buildBytes(pkt){
  if (BYTE_CACHE[pkt.seq]) return BYTE_CACHE[pkt.seq];
  const lay = layoutOf(pkt), L = pkt.len;
  const raw = new Uint8Array(L), rnd = mulberry32(pkt.seq * 2654435761 + 17);
  const src = ipv4Of(pkt.src), dst = ipv4Of(pkt.dst), sp = portOf(pkt.src), dp = portOf(pkt.dst);
  /* IPv4 头（20 B）：版本/IHL、总长、ID、Flags/Frag、TTL=64、协议、首部校验、源/目的地址 */
  raw[0] = 0x45; raw[1] = 0x00; raw[2] = (L >> 8) & 255; raw[3] = L & 255;
  raw[4] = (pkt.seq * 7) & 255; raw[5] = 0x2B; raw[6] = 0x40; raw[7] = 0x00;
  raw[8] = 0x40; raw[9] = lay.udp ? 0x11 : 0x06; raw[10] = 0x6A; raw[11] = 0x3F;
  for (let i = 0; i < 4; i++){ raw[12 + i] = src[i] || 0; raw[16 + i] = dst[i] || 0; }
  /* TCP / UDP 头 */
  const t = 20;
  raw[t] = (sp >> 8) & 255; raw[t + 1] = sp & 255; raw[t + 2] = (dp >> 8) & 255; raw[t + 3] = dp & 255;
  if (lay.udp){
    raw[t + 4] = ((L - 20) >> 8) & 255; raw[t + 5] = (L - 20) & 255;
  } else {
    raw[t + 4] = 0x91; raw[t + 5] = 0xA4; raw[t + 6] = 0x80; raw[t + 7] = 0x18;
    raw[t + 12] = 0x50; raw[t + 13] = 0x18; raw[t + 14] = 0x01; raw[t + 15] = 0xF5;
  }
  let pos = lay.ipHdr + lay.trHdr;
  if (pkt.proto === 'TLS 1.3' || pkt.proto === 'TLS 1.2'){
    /* TLS 记录头：ContentType=ApplicationData(0x17) · LegacyVersion 0x0303 · 记录长度 */
    raw[pos] = 0x17; raw[pos + 1] = 0x03; raw[pos + 2] = 0x03;
    const rl = Math.max(0, L - pos - 5);
    raw[pos + 3] = (rl >> 8) & 255; raw[pos + 4] = rl & 255; pos += 5;
    for (let i = pos; i < L; i++) raw[i] = Math.floor(rnd() * 256);
  } else if (pkt.proto === 'QUIC'){
    /* QUIC Short Header（I=1 · 固定位 0x40 · 保护位 0x03）示意 */
    raw[pos] = 0xC3; raw[pos + 1] = 0x00; raw[pos + 2] = 0x00; raw[pos + 3] = 0x00; raw[pos + 4] = 0x01; pos += 5;
    for (let i = pos; i < L; i++) raw[i] = Math.floor(rnd() * 256);
  } else if (pkt.proto === 'SSH'){
    raw[pos] = 0x00; raw[pos + 1] = 0x00; raw[pos + 2] = 0x00; raw[pos + 3] = 0x4C; raw[pos + 4] = 0x06; pos += 5;
    for (let i = pos; i < L; i++) raw[i] = Math.floor(rnd() * 256);
  } else {
    /* 明文协议（mDNS）：可读查询名占位，便于在文本列看到可打印字符 */
    const phrase = TEXT_ENC.encode('_services._dns-sd._udp.local');
    for (let i = pos; i < L; i++) raw[i] = phrase[(i - pos) % phrase.length];
  }
  const payload = raw.slice(lay.ipHdr + lay.trHdr);
  let stream = null;
  if (!lay.udp){
    /* 重组流：前面 32 B 为流内前置数据 + 本包载荷；流内偏移 0x004A00，本包自 0x004A20 起 */
    stream = new Uint8Array(32 + payload.length);
    for (let i = 0; i < 32; i++) stream[i] = Math.floor(rnd() * 256);
    stream.set(payload, 32);
  }
  let plain = null;
  if (lay.enc && pkt.proto !== 'SSH'){
    let text;
    if (pkt.app === 'chrome'){
      text = 'GET /api/v2/profile?user=lin&locale=zh-CN HTTP/1.1\r\nHost: www.google.com\r\nUser-Agent: Mozilla/5.0 (Windows NT 10.0; Win64; x64)\r\nAccept: */*\r\nAccept-Encoding: gzip, br\r\nConnection: keep-alive\r\n\r\n';
    } else if (pkt.app === 'dingtalk'){
      text = 'POST /api/v1/messages HTTP/1.1\r\nHost: open.dingtalk.com\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: 62\r\n\r\n{"text":"你好，抓包学习","seq":' + pkt.seq + ',"ok":true}';
    } else if (pkt.app === 'wechat'){
      text = 'POST /cgi-bin/mmwebwx-bin/webwxsync HTTP/1.1\r\nHost: wx.qq.com\r\nContent-Type: application/json\r\n\r\n{"syncKey":"' + pkt.seq + '","text":"微信消息同步"}';
    } else {
      text = 'GET /v1/update/manifest.json HTTP/1.1\r\nHost: update.example.com\r\nAccept: application/json\r\n\r\n{"channel":"stable"}';
    }
    plain = TEXT_ENC.encode(text);
  }
  BYTE_CACHE[pkt.seq] = { raw: raw, payload: payload, stream: stream, plain: plain, lay: lay };
  return BYTE_CACHE[pkt.seq];
}

/* 五种字节来源（ByteViewSource），不可用来源带明确原因（B4） */
function buildSources(pkt){
  const c = buildBytes(pkt), lay = c.lay, reveal = state.revealDecrypted;
  const list = [];
  list.push({ key:'raw', label:'原始帧', bytes:c.raw, available:true, note:'IP 层原始帧（偏移 0 = IP 头）' });
  list.push({ key:'payload', label:'传输载荷', bytes:c.payload, available:true, note:(lay.udp ? 'UDP' : 'TCP') + ' 载荷（去掉 20 B IP 头与 ' + lay.trHdr + ' B ' + (lay.udp ? 'UDP' : 'TCP') + ' 头）' });
  list.push({ key:'stream', label:'重组流', bytes:c.stream, available:!!c.stream, reason: lay.udp ? 'UDP 无连接，不重组' : '', streamOffset: lay.udp ? null : 0x4A00,
    note: lay.udp ? '' : 'TCP 重组流区间 · 流内偏移 0x004A00（本包自 0x004A20 起）' });
  let plainReason = '';
  if (!c.plain) plainReason = (pkt.proto === 'SSH') ? 'SSH 密钥未加载（无 NSS Key Log）' : '明文协议无需解密（请查看传输载荷）';
  else if (!reveal) plainReason = '需开启“明文显示”';
  list.push({ key:'plain', label:'解密后明文', bytes:c.plain, available: !!c.plain && reveal, reason: plainReason, requiresReveal:true,
    note:'已解密 · 仅本机显示（不写日志/诊断包/崩溃报告）' });
  list.push({ key:'modified', label:'改包预览', bytes:null, available:false, reason:'仅在改包工作台干跑预览后可用', note:'' });
  return list;
}

/* 文本编码：Auto = 严格 UTF-8 校验 → 失败回退 Latin-1（B6）；显式 utf8 失败同样回退并标记 */
function effectiveEncoding(data, enc){
  if (enc === 'ascii') return { effective:'ASCII', key:'ascii', fallback:false };
  if (enc === 'latin1') return { effective:'Latin-1', key:'latin1', fallback:false };
  let ok = true;
  try { new TextDecoder('utf-8', { fatal:true }).decode(data); } catch (e) { ok = false; }
  if (ok) return { effective:'UTF-8', key:'utf8', fallback:false };
  return { effective:'Latin-1', key:'latin1', fallback:true };
}

function resolveView(pkt){
  const b = state.binv;
  const sources = buildSources(pkt);
  let src = null;
  for (let i = 0; i < sources.length; i++){ if (sources[i].key === b.source) src = sources[i]; }
  if (!src || !src.available) src = sources[0];
  const data = src.bytes || new Uint8Array(0);
  const e = effectiveEncoding(data, b.encoding);
  return { pkt:pkt, sources:sources, src:src, data:data, eff:e.effective, effKey:e.key, fallback:e.fallback, totalLen: (src.key === 'raw' ? pkt.len : data.length) };
}

/* 协议分区（由解析字段偏移得出；来源为重组流时不给分区） */
function regionsOf(pkt, src, len){
  const lay = layoutOf(pkt);
  const encLabel = pkt.proto === 'SSH' ? 'SSH 密文' : (pkt.proto === 'QUIC' ? 'QUIC 加密载荷' : 'TLS 记录（加密）');
  if (src.key === 'raw'){
    const r = [{ start:0, len:Math.min(lay.ipHdr, len), kind:'network', label:'IPv4 头' }];
    if (len > lay.ipHdr) r.push({ start:lay.ipHdr, len:Math.min(lay.trHdr, len - lay.ipHdr), kind:'transport', label: lay.udp ? 'UDP 头' : 'TCP 头' });
    const appStart = lay.ipHdr + lay.trHdr;
    if (len > appStart) r.push({ start:appStart, len:len - appStart, kind: lay.enc ? 'tls' : 'app', label: lay.enc ? encLabel : '应用数据（明文）' });
    return r;
  }
  if (src.key === 'payload'){
    return [{ start:0, len:len, kind: lay.enc ? 'tls' : 'app', label: lay.enc ? encLabel : '应用数据（明文）' }];
  }
  if (src.key === 'plain') return [{ start:0, len:len, kind:'app', label:'应用层明文（HTTP/1.1）' }];
  return [];
}
function regionAt(regions, off){
  for (let i = 0; i < regions.length; i++){ const r = regions[i]; if (off >= r.start && off < r.start + r.len) return r; }
  return null;
}

/* 文本列：每字节一列；多字节 UTF-8 字符占首字节列，续字节列留空（B7 列对齐） */
function textCells(lineBytes, effKey){
  const cells = [];
  if (effKey === 'utf8'){
    let i = 0;
    while (i < lineBytes.length){
      const b = lineBytes[i];
      if (b < 0x80){
        cells.push({ ch:(b >= 0x20 && b !== 0x7F) ? String.fromCharCode(b) : '·', start:i, len:1 });
        i++; continue;
      }
      let n = 0, cp = 0;
      if (b >= 0xC2 && b <= 0xDF){ n = 2; cp = b & 0x1F; }
      else if (b >= 0xE0 && b <= 0xEF){ n = 3; cp = b & 0x0F; }
      else if (b >= 0xF0 && b <= 0xF4){ n = 4; cp = b & 0x07; }
      if (!n){ cells.push({ ch:'·', start:i, len:1 }); i++; continue; }
      if (i + n > lineBytes.length){
        for (let k = 0; i + k < lineBytes.length; k++) cells.push({ ch: k === 0 ? '·' : '', start:i + k, len:1, cont: k > 0 });
        break;
      }
      let ok = true;
      for (let k = 1; k < n; k++){ const c = lineBytes[i + k]; if ((c & 0xC0) !== 0x80){ ok = false; break; } cp = (cp << 6) | (c & 0x3F); }
      if (!ok){ cells.push({ ch:'·', start:i, len:1 }); i++; continue; }
      cells.push({ ch:String.fromCodePoint(cp), start:i, len:n });
      for (let k = 1; k < n; k++) cells.push({ ch:'', start:i + k, len:1, cont:true });
      i += n;
    }
    return cells;
  }
  for (let i = 0; i < lineBytes.length; i++){
    const b = lineBytes[i];
    let ch;
    if (effKey === 'ascii') ch = (b >= 0x20 && b <= 0x7E) ? String.fromCharCode(b) : '·';
    else ch = (b >= 0x20 && b !== 0xAD && !(b >= 0x7F && b <= 0x9F)) ? String.fromCharCode(b) : '·';
    cells.push({ ch:ch, start:i, len:1 });
  }
  return cells;
}

function hexSelRange(){
  const b = state.binv;
  if (b.selStart == null || b.selEnd == null) return null;
  return [Math.min(b.selStart, b.selEnd), Math.max(b.selStart, b.selEnd)];
}

function selInfoText(){
  const b = state.binv;
  if (!b.open || b.pktId == null) return '';
  const pkt = PACKETS.find(p => p.seq === b.pktId);
  if (!pkt) return '';
  const view = resolveView(pkt), data = view.data;
  const r = hexSelRange();
  if (!r) return '未选中字节 · 点击字节或字符（Shift+点击扩选）· 来源：' + view.src.label;
  const a = Math.max(0, r[0]), z = Math.min(data.length - 1, r[1]);
  const len = z - a + 1;
  const sample = Array.from(data.subarray(a, Math.min(z + 1, a + 8))).map(x => x.toString(16).padStart(2, '0').toUpperCase()).join(' ');
  /* 联动信息：同一 ByteSelection 映射到文本片段（多字节 UTF-8 整字） */
  let txt = textOfSlice(data.subarray(a, z + 1), view.effKey);
  txt = txt.replace(/\s+/g, ' ');
  const tPrev = txt.length > 20 ? txt.slice(0, 20) + '…' : txt;
  return '偏移 0x' + hexDigits(a, 4) + '–0x' + hexDigits(z, 4) + ' · ' + len + ' 字节 · ' + sample + (len > 8 ? ' …' : '') + ' · 文本「' + tPrev + '」 · 来源 ' + view.src.label;
}

/* ---------- v2.9.1：行号/字节标尺、查找、选区备注 ---------- */
function notesFor(pktId, source){
  const k = pktId + ':' + source;
  if (!BIN_NOTES.has(k)) BIN_NOTES.set(k, []);
  return BIN_NOTES.get(k);
}
function overlapsRange(start, end, list){
  if (!list || !list.length) return false;
  for (let i = 0; i < list.length; i++){
    const x = list[i], xe = x.start + x.len - 1;
    if (!(xe < start || x.start > end)) return true;
  }
  return false;
}
function overlapsHit(start, end, hits){
  if (!hits || !hits.length) return false;
  for (let i = 0; i < hits.length; i++){
    const h = hits[i], he = h.start + h.len - 1;
    if (!(he < start || h.start > end)) return true;
  }
  return false;
}
/* 查找查询解析：Auto = 含空格/0x/≥4 位偶数十六进制按 Hex，否则按文本（UTF-8） */
function parseFindPattern(q, mode){
  const raw = (q || '').trim();
  if (!raw) return { error:'' };
  let hex = mode === 'hex';
  const cleaned = raw.replace(/^0x/i, '').replace(/[\s,]/g, '');
  if (mode === 'auto'){
    hex = /^[0-9a-fA-F]+$/.test(cleaned) && cleaned.length % 2 === 0 && (/\s/.test(raw) || /^0x/i.test(raw) || cleaned.length >= 4);
  }
  if (hex){
    if (!/^[0-9a-fA-F]+$/.test(cleaned) || cleaned.length % 2 !== 0 || !cleaned.length)
      return { error:'Hex 查询需为偶数位十六进制（如 45 00 7f）' };
    const bytes = new Uint8Array(cleaned.length / 2);
    for (let i = 0; i < bytes.length; i++) bytes[i] = parseInt(cleaned.slice(i * 2, i * 2 + 2), 16);
    return { type:'hex', bytes:bytes, label:'Hex ' + Array.from(bytes).map(x => x.toString(16).padStart(2, '0')).join(' ') };
  }
  const bytes = new TextEncoder().encode(raw);
  return { type:'text', bytes:bytes, label:'文本「' + raw + '」' };
}
function recomputeFind(view){
  const f = state.binv.find;
  f.error = ''; f.hits = []; f.pattern = '';
  const q = (f.query || '').trim();
  if (!q){ f.idx = -1; return; }
  const pat = parseFindPattern(q, f.mode);
  if (pat.error){ f.error = pat.error; f.idx = -1; return; }
  f.pattern = pat.label;
  const data = view.data, n = pat.bytes.length;
  if (n < 1 || n > data.length){ f.idx = -1; return; }
  const hits = [];
  for (let i = 0; i <= data.length - n; i++){
    let ok = true;
    for (let k = 0; k < n; k++){ if (data[i + k] !== pat.bytes[k]){ ok = false; break; } }
    if (ok){ hits.push({ start:i, len:n }); if (hits.length >= 500) break; i += n - 1; }
  }
  f.hits = hits;
  if (f.idx < 0 || f.idx >= hits.length) f.idx = hits.length ? 0 : -1;
}
function scrollCurrentHit(){
  setTimeout(() => {
    const el = document.querySelector('#stage .hb.hit-cur, #stage .tc.hit-cur');
    if (el && el.scrollIntoView) el.scrollIntoView({ block:'center', inline:'nearest' });
  }, 0);
}
function openFind(){
  const b = state.binv; if (!b.open) return;
  b.find.open = true;
  render();
  const inp = document.querySelector('#stage [data-role="bin-find"]');
  if (inp){ inp.focus(); try { inp.select(); } catch (e) {} }
}
function closeFind(){
  const b = state.binv; b.find.open = false; render();
}
function applyFindInput(el){
  const b = state.binv; if (!b.open || b.pktId == null) return;
  const pkt = PACKETS.find(p => p.seq === b.pktId); if (!pkt) return;
  const view = resolveView(pkt);
  b.find.query = el.value; b.find.idx = 0;
  recomputeFind(view);
  if (b.find.hits.length){
    const h = b.find.hits[0];
    b.anchor = h.start; b.selStart = h.start; b.selEnd = h.start + h.len - 1;
  }
  render();
  const inp = document.querySelector('#stage [data-role="bin-find"]');
  if (inp){ inp.focus(); try { inp.setSelectionRange(inp.value.length, inp.value.length); } catch (e) {} }
  scrollCurrentHit();
}
function findStep(dir){
  const b = state.binv; if (!b.open || b.pktId == null) return;
  const pkt = PACKETS.find(p => p.seq === b.pktId); if (!pkt) return;
  const view = resolveView(pkt);
  if (!b.find.open) b.find.open = true;
  recomputeFind(view);
  const f = b.find;
  if (f.error){ render(); toast(f.error); return; }
  if (!f.hits.length){ render(); toast(f.query.trim() ? '未找到匹配：' + (f.pattern || f.query) : '请输入查找内容（Hex 如 45 00 或文本）'); return; }
  f.idx = f.idx < 0 ? 0 : (f.idx + (dir || 1) + f.hits.length) % f.hits.length;
  const h = f.hits[f.idx];
  b.anchor = h.start; b.selStart = h.start; b.selEnd = h.start + h.len - 1;
  render(); scrollCurrentHit();
}
function findNextFromSelection(){
  const b = state.binv; if (!b.open || b.pktId == null) return;
  const pkt = PACKETS.find(p => p.seq === b.pktId); if (!pkt) return;
  const view = resolveView(pkt);
  const r = hexSelRange();
  if (r){
    const bytes = Array.from(view.data.subarray(r[0], r[1] + 1)).map(x => x.toString(16).padStart(2, '0')).join(' ');
    b.find.open = true; b.find.mode = 'hex'; b.find.query = bytes; b.find.idx = 0;
    recomputeFind(view);
    const hits = b.find.hits;
    if (hits.length){
      /* 当前选区即第 0 处：跳到下一处（仅一处时停留原处） */
      const cur = hits.findIndex(h => h.start === r[0] && h.len === (r[1] - r[0] + 1));
      b.find.idx = hits.length > 1 ? (Math.max(cur, 0) + 1) % hits.length : Math.max(cur, 0);
      const h = hits[b.find.idx];
      b.anchor = h.start; b.selStart = h.start; b.selEnd = h.start + h.len - 1;
    }
    render(); scrollCurrentHit();
    toast('已按选区字节查找：' + bytes + '（命中 ' + b.find.hits.length + ' 处）');
  } else {
    openFind();
  }
}
/* 选区备注：Hex 选区与文本选区共用同一 ByteRange 锚点 */
function addNoteStart(){
  const b = state.binv; if (!b.open) return;
  const r = hexSelRange();
  if (!r){ toast('请先在二进制列或文本列选择字节/字符（Shift+点击扩选），再添加备注'); return; }
  b.noteDraft = { start:r[0], len:r[1] - r[0] + 1, text:'' };
  render();
  const inp = document.querySelector('#stage [data-role="bin-note-input"]');
  if (inp) inp.focus();
}
function saveNote(){
  const b = state.binv, d = b.noteDraft; if (!d) return;
  const txt = (d.text || '').trim();
  if (!txt){ toast('备注内容不能为空'); return; }
  const arr = notesFor(b.pktId, b.source);
  arr.push({ start:d.start, len:d.len, text:txt, at:Date.now() });
  b.notes = arr; b.noteDraft = null;
  render();
  toast('已为选区添加备注（ByteRange 0x' + hexDigits(d.start, 4) + '–0x' + hexDigits(d.start + d.len - 1, 4) + ' · ' + d.len + ' B，原型示意）');
}
function cancelNote(){ state.binv.noteDraft = null; render(); }
function jumpNote(idx){
  const b = state.binv, n = (b.notes || [])[idx]; if (!n) return;
  b.anchor = n.start; b.selStart = n.start; b.selEnd = n.start + n.len - 1;
  render();
  setTimeout(() => {
    const el = document.querySelector('#stage .hb.sel');
    if (el && el.scrollIntoView) el.scrollIntoView({ block:'center', inline:'nearest' });
  }, 0);
}

/* 字节视图行渲染：行号 + 偏移列 + Hex 列（字节按钮，带分区色/命中/备注）+ 文本列（字符按钮，UTF-8 多字节整字映射） */
function renderHexTable(view, mobile){
  const pkt = view.pkt, data = view.data, b = state.binv;
  const bpr = b.bytesPerRow, upper = b.upper, base = b.offsetBase;
  const spaced = b.spaced !== false;
  const groupSize = 8;
  const hexw = bpr * (spaced ? 3 : 2) + Math.floor((bpr - 1) / groupSize) * (spaced ? 1 : 0.9);
  const regions = b.showRegions ? regionsOf(pkt, view.src, data.length) : [];
  const r = hexSelRange();
  const lo = r ? r[0] : -1, hi = r ? r[1] : -1;
  const f = b.find || {};
  const hits = f.open ? (f.hits || []) : [];
  const curHit = f.idx >= 0 && hits[f.idx] ? hits[f.idx] : null;
  const notes = b.notes || [];
  const rows = [];
  for (let rowStart = 0, rowNo = 1; rowStart < data.length; rowStart += bpr, rowNo++){
    const rowEnd = Math.min(rowStart + bpr, data.length);
    const lineBytes = data.subarray(rowStart, rowEnd);
    const offTxt = base === 10 ? String(rowStart) : hexDigits(rowStart, mobile ? 4 : 8);
    let hexHtml = '';
    for (let i = 0; i < lineBytes.length; i++){
      const abs = rowStart + i, val = lineBytes[i];
      const reg = regionAt(regions, abs);
      const sel = r && abs >= lo && abs <= hi;
      const hit = overlapsHit(abs, abs, hits);
      const cur = curHit && abs >= curHit.start && abs <= curHit.start + curHit.len - 1;
      const noted = overlapsRange(abs, abs, notes);
      const hx = val.toString(16).padStart(2, '0');
      const tip = '偏移 0x' + hexDigits(abs, 4) + ' (' + abs + ') · 行 ' + rowNo + ' · 列 ' + (i + 1) + ' · 0x' + hx.toUpperCase() + (reg ? ' · ' + reg.label : '') + ' · 点击选择，Shift+点击扩选';
      hexHtml += '<button class="hb' + (reg ? ' rg-' + reg.kind : '') + (sel ? ' sel' : '') + (hit ? ' hit' : '') + (cur ? ' hit-cur' : '') + (noted ? ' noted' : '') + '" data-act="hex-byte" data-off="' + abs + '" title="' + esc(tip) + '" aria-label="字节 ' + abs + ' 值 0x' + hx.toUpperCase() + '">' + (upper ? hx.toUpperCase() : hx) + '</button>';
      if ((i + 1) % groupSize === 0 && i < lineBytes.length - 1) hexHtml += '<span class="hgap" aria-hidden="true"></span>';
    }
    const cells = textCells(lineBytes, view.effKey);
    let txtHtml = '';
    for (let i = 0; i < cells.length; i++){
      const c = cells[i], abs = rowStart + c.start;
      if (c.cont){
        /* 多字节 UTF-8 续字节列：留空但参与选区/命中/备注高亮（整字覆盖全部字节列） */
        const csel = r && abs >= lo && abs <= hi;
        const chit = overlapsHit(abs, abs, hits);
        const ccur = curHit && abs >= curHit.start && abs <= curHit.start + curHit.len - 1;
        const cnote = overlapsRange(abs, abs, notes);
        txtHtml += '<span class="tc cont' + (csel ? ' sel' : '') + (chit ? ' hit' : '') + (ccur ? ' hit-cur' : '') + (cnote ? ' noted' : '') + '" data-off="' + abs + '" data-cont="1" aria-hidden="true"></span>';
        continue;
      }
      const endAbs = abs + c.len - 1;
      const sel = r && !(endAbs < lo || abs > hi);
      const hit = overlapsHit(abs, endAbs, hits);
      const cur = curHit && !(curHit.start + curHit.len - 1 < abs || curHit.start > endAbs);
      const noted = overlapsRange(abs, endAbs, notes);
      const ch = c.ch === ' ' ? '\u00A0' : c.ch;
      txtHtml += '<button class="tc' + (sel ? ' sel' : '') + (hit ? ' hit' : '') + (cur ? ' hit-cur' : '') + (noted ? ' noted' : '') + '" style="--len:' + c.len + '" data-act="hex-char" data-off="' + abs + '" data-len="' + c.len + '" title="字符偏移 0x' + hexDigits(abs, 4) + (c.len > 1 ? ' · UTF-8 ' + c.len + ' 字节整字' : '') + '" aria-label="文本 ' + abs + '">' + esc(ch) + '</button>';
    }
    rows.push('<div class="hrow" role="row"><span class="h-ln" role="rowheader">' + rowNo + '</span><span class="h-off" role="rowheader">' + esc(offTxt) + '</span><span class="h-hex" role="gridcell">' + hexHtml + '</span><span class="h-txt" role="gridcell">' + txtHtml + '</span></div>');
  }
  /* 字节序号标尺：00 01 … 0F，与下方 Hex 列逐字节对齐（数字标记表头） */
  let idxHtml = '';
  for (let i = 0; i < bpr; i++){
    idxHtml += '<span class="hix" aria-hidden="true">' + i.toString(16).padStart(2, '0').toUpperCase() + '</span>';
    if ((i + 1) % groupSize === 0 && i < bpr - 1) idxHtml += '<span class="hgap" aria-hidden="true"></span>';
  }
  const encLabel = esc(view.eff) + (view.fallback ? ' · 回退' : '');
  const hexHead = 'Hex（每字节 2 位' + (spaced ? ' + 空格' : '·紧凑') + (bpr >= 16 ? ' · 8B 分组' : '') + '）' + (upper ? ' 大写' : '');
  const textHead = '文本（' + encLabel + '）';
  return '<div class="hexpane' + (mobile ? ' hx-mobile' : '') + (spaced ? ' spaced' : ' compact') + '" style="--bpr:' + bpr + ';--hexw:' + hexw + 'ch" role="presentation">'
    + '<div class="hcolhead" role="row"><span class="h-ln" role="columnheader" title="行号（从 1 开始）">行号</span><span class="h-off" role="columnheader" title="偏移（' + (base === 10 ? '十进制' : '十六进制') + '）">偏移</span><span class="h-hex" role="columnheader">' + esc(hexHead) + '</span><span class="h-txt" role="columnheader" title="文本列：每字节一列，不可打印显示 ·">' + esc(textHead) + '</span></div>'
    + '<div class="hsubhead" role="row"><span class="h-ln" aria-hidden="true"></span><span class="h-off" aria-hidden="true"></span><span class="h-hex h-idx" role="columnheader" title="字节序号（行内第 0 字节起）">' + idxHtml + '</span><span class="h-txt" aria-hidden="true"></span></div>'
    + rows.join('')
    + (data.length === 0 ? '<div class="hex-empty">该来源暂无可显示字节</div>' : '')
    + '</div>';
}

/* 仅刷新选区高亮与状态条，不重渲染整页（避免点击字节时重建全部行） */
function paintHexSelection(){
  const stage = document.getElementById('stage');
  if (!stage) return;
  const r = hexSelRange();
  const lo = r ? r[0] : -1, hi = r ? r[1] : -1;
  stage.querySelectorAll('.hb').forEach(el => {
    const o = Number(el.dataset.off);
    el.classList.toggle('sel', !!r && o >= lo && o <= hi);
  });
  stage.querySelectorAll('.tc').forEach(el => {
    const o = Number(el.dataset.off);
    if (el.classList.contains('cont')){
      if (el.dataset.off != null) el.classList.toggle('sel', !!r && o >= lo && o <= hi);
      return;
    }
    const l = Number(el.dataset.len || 1);
    el.classList.toggle('sel', !!r && !(o + l - 1 < lo || o > hi));
  });
  const text = selInfoText();
  const a = document.getElementById('binSelInfo'); if (a) a.textContent = text;
  const b = document.getElementById('mBinSelInfo'); if (b) b.textContent = text;
}

function legendHtml(regions){
  if (!regions || !regions.length) return '<span class="lg">当前来源不叠加协议分区（重组流仅按消息边界划分）</span>';
  return regions.map(r => '<span class="lg rg-' + r.kind + '"><i></i>' + esc(r.label) + ' · 0x' + hexDigits(r.start, 4) + '–0x' + hexDigits(r.start + r.len - 1, 4) + '（' + r.len + ' B）</span>').join('');
}

/* ---------- 选区格式化与复制（Hex / 文本 / C 数组 / Base64；.bin 走导出用例） ---------- */
function rangeOfSelection(total){
  const b = state.binv, r = hexSelRange();
  if (!r) return [0, Math.max(0, total - 1)];
  return [Math.max(0, r[0]), Math.min(total - 1, r[1])];
}
function textOfSlice(sub, effKey){
  let out = '';
  for (let i = 0; i < sub.length; i += 256){
    const chunk = sub.subarray(i, Math.min(sub.length, i + 256));
    const cells = textCells(chunk, effKey);
    for (let k = 0; k < cells.length; k++){ if (!cells[k].cont) out += cells[k].ch; }
  }
  return out;
}
function formatSlice(data, a, z, fmt, effKey){
  const sub = data.subarray(a, z + 1);
  const bytes = Array.from(sub);
  const bpr = 16;
  if (fmt === 'text' || fmt === 'textonly') return textOfSlice(sub, effKey);
  if (fmt === 'carray'){
    const lines = [], per = 12;
    for (let i = 0; i < bytes.length; i += per){
      lines.push('  ' + bytes.slice(i, i + per).map(x => '0x' + x.toString(16).padStart(2, '0')).join(', '));
    }
    return '{\n' + lines.join(',\n') + '\n}';
  }
  if (fmt === 'base64'){
    let bin = '';
    for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
    return btoa(bin);
  }
  const lines = [];
  for (let i = 0; i < bytes.length; i += bpr){
    const chunk = bytes.slice(i, i + bpr);
    const hx = chunk.map(x => x.toString(16).padStart(2, '0').toUpperCase()).join(' ');
    lines.push(fmt === 'hex' ? hexDigits(a + i, 8) + '  ' + hx : hx);
  }
  return lines.join('\n');
}
function copyText(text, okMsg){
  let done = false;
  try {
    if (navigator.clipboard && navigator.clipboard.writeText){
      navigator.clipboard.writeText(text).catch(() => {});
      done = true;
    }
  } catch (e) {}
  if (!done){
    try {
      const ta = document.createElement('textarea');
      ta.value = text; ta.style.position = 'fixed'; ta.style.opacity = '0';
      document.body.appendChild(ta); ta.select(); document.execCommand('copy'); document.body.removeChild(ta);
      done = true;
    } catch (e) {}
  }
  toast(okMsg || '已复制（原型示意）');
}
function copyPkt(pkt, fmt){
  const view = resolveView(pkt);
  const data = view.data;
  const r = fmt === 'summary' ? [0, Math.min(7, data.length - 1)] : rangeOfSelection(data.length);
  const text = formatSlice(data, r[0], r[1], fmt, view.effKey);
  const names = { hex:'Hex（带偏移）', text:'文本', carray:'C 数组', base64:'Base64' };
  copyText(text, '已复制包 #' + pkt.seq + ' 的 ' + (names[fmt] || fmt) + '（' + (r[1] - r[0] + 1) + ' 字节，原型示意）');
}
function copySel(fmt){
  const b = state.binv;
  const pkt = PACKETS.find(p => p.seq === b.pktId);
  const view = resolveView(pkt), data = view.data;
  const r = hexSelRange();
  if (!r){ toast('请先选择字节或字符'); closeMenu(); return; }
  const text = formatSlice(data, r[0], r[1], fmt, view.effKey);
  const names = { hex:'Hex（不带偏移）', hexoffsets:'Hex（带偏移）', text:'文本', carray:'C 数组', base64:'Base64' };
  copyText(text, '已复制选区 ' + names[fmt] + '（' + (r[1] - r[0] + 1) + ' 字节，原型示意）');
  closeMenu();
}

/* ---------- 上下文菜单：模型（模拟 ContextMenuService + ContextMenuCommandCatalog 输出） ---------- */
