/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 筛选投影、字段写回、表单小件（sec/seg/tag/toast）
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function workPkts(){
  const f = state.filter;
  return PACKETS.filter(p => {
    if (f.dir !== 'all' && p.dir !== f.dir) return false;
    if (f.proto === 'TCP' && !/TCP|TLS|SSH/.test(p.stack)) return false;
    if (f.proto === 'UDP' && !/UDP/.test(p.stack)) return false;
    if (f.proto === 'HTTP' && p.method === '—') return false;
    /* v3.12：Fatbeans 快捷筛选新增 HTTPS（TLS/SSL 或 https/wss 地址）与 WS/WSS（WebSocket 事务） */
    if (f.proto === 'HTTPS' && !/HTTPS|TLS|SSL/i.test(p.proto + ' ' + p.stack + ' ' + p.url)) return false;
    if (f.proto === 'WS' && !/WebSocket|WSS|\bWS\b/i.test(p.proto + ' ' + p.stack + ' ' + p.url)) return false;
    if (f.method !== 'all' && p.method !== f.method) return false;
    if (f.status !== 'all' && p.status !== f.status) return false;
    /* v3.18：右键「按应用筛选」写入 f.app（'all' = 不筛），与其它维度叠加。
     * CHANNELS[mode].filter 与「清空筛选」构造的对象只有 dir/proto/method/status 四个键，
     * 缺 app 时按「不过滤」处理——否则 undefined !== 'all' 会把整片列表剔除（应用 / Web 页显示 0 条）。 */
    if (f.app && f.app !== 'all' && (p.app || 'unknown') !== f.app) return false;
    return true;
  });
}
/* v3.17：移动端列表投影（搜索词 + 归属筛选；桌面筛选仍走 workPkts） */
function mobilePkts(){
  const kw = String(state.mQuery || '').trim().toLowerCase();
  return workPkts().filter(p => {
    if (state.mOwner === 'owned' && !(p.owner === 'exact' || p.owner === 'high')) return false;
    if (state.mOwner === 'unowned' && !(p.owner === 'inferred' || p.owner === 'unknown')) return false;
    if (!kw) return true;
    return (p.seq + ' ' + p.time + ' ' + p.proto + ' ' + p.stack + ' ' + p.url + ' ' + appOf(p).name).toLowerCase().indexOf(kw) >= 0;
  });
}
function setField(path, val){
  const seg = String(path).split('.');
  const root = seg.length > 1 ? FIELD_ROOTS[seg[0]] : state;
  if (!root) return null;
  const key = seg.length > 1 ? seg[1] : seg[0];
  const old = root[key];
  root[key] = (typeof old === 'number' && /^-?\d+$/.test(String(val))) ? Number(val) : val;
  return root[key];
}

/* —— 通用小件 —— */
function sec(title, inner){
  return '<div class="dp-sec"><h5>' + esc(title) + '</h5>' + inner + '</div>';
}
function seg(items, cur, act, key){
  return '<div class="seg">' + items.map(([v, label]) =>
    '<button class="' + (cur === v ? 'on' : '') + '" data-act="' + act + '" data-key="' + (key || '') + '" data-value="' + v + '">' + esc(label) + '</button>').join('') + '</div>';
}
/* v3.24：面板内容通用件（面板内容增强，规范 §26.3.2）——
 * kpiRow：顶部指标卡行（[标签, 值, 副标?]），窄坞自动 2 列、弹窗自动铺满；
 * dpCols：弹窗内「左清单 + 右主体」双栏，移动端自动叠为单列；
 * dpItem：清单项按钮（选中态 on、data-act + data-value 走统一动作路由） */
function kpiRow(items){
  if (!items || !items.length) return '';
  return '<div class="kpi-row">' + items.map(k =>
    '<div class="kpi"><b>' + esc(String(k[1])) + '</b><span>' + esc(String(k[0])) + '</span>'
    + (k[2] ? '<i>' + esc(String(k[2])) + '</i>' : '') + '</div>').join('') + '</div>';
}
function dpCols(side, main){
  return '<div class="dp-cols"><div class="dp-col-side">' + side + '</div><div class="dp-col-main">' + main + '</div></div>';
}
function dpItem(on, act, value, title, sub){
  return '<button class="dp-item' + (on ? ' on' : '') + '" data-act="' + act + '" data-value="' + esc(String(value)) + '">'
    + '<b>' + esc(String(title)) + '</b>' + (sub ? '<span>' + esc(String(sub)) + '</span>' : '') + '</button>';
}
/* v3.26：面板易用性内容件（规范 §26.3.2 易用性增强）——
 * dpFilter(pid, ph)：双栏左清单的过滤框（data-role="dp-filter" 实时写回 state.dpQuery[pid]；重渲染经 data-focus 保持焦点）；
 * dpFilterHit(pid, text) / dpCountText(pid, shown, total)：按查询词命中与「匹配 / 总数」计数；
 * dpEmpty(icon, title, hint, action)：统一空状态（图标 + 标题 + 原因 + 可选主操作），替代只写一句 dp-hint 的空白。 */
function dpQueryOf(pid){ return String((state.dpQuery && state.dpQuery[pid]) || '').trim().toLowerCase(); }
function dpFilterHit(pid, text){ const q = dpQueryOf(pid); return !q || String(text).toLowerCase().indexOf(q) >= 0; }
function dpCountText(pid, shown, total){ return dpQueryOf(pid) ? (shown + ' / ' + total) : String(total); }
function dpFilter(pid, ph){
  return '<label class="dp-filter">' + ic('search', 12)
    + '<input class="inp" data-role="dp-filter" data-panel="' + pid + '" data-focus="dpq-' + pid + '" type="text" placeholder="' + esc(ph || '过滤清单…') + '" value="' + esc((state.dpQuery && state.dpQuery[pid]) || '') + '" autocomplete="off" spellcheck="false" aria-label="过滤清单"></label>';
}
function dpEmpty(icon, title, hint, action){
  return '<div class="dp-empty">' + ic(icon || 'search', 18)
    + '<b>' + esc(title) + '</b>' + (hint ? '<span>' + esc(hint) + '</span>' : '') + (action || '') + '</div>';
}
function stTag(st){
  const s = PKT_STATUS[st] || PKT_STATUS.pass;
  return '<span class="stt ' + s.cls + '">' + s.label + '</span>';
}
function dispatchToast(msg){ toast(msg); }

/* —— v3.17：导出（HAR / 诊断快照）——本地生成并下载，不上传、不含载荷 —— */
function absUrl(p){
  const u = String(p.url || '');
  if (/^[a-z]+:\/\//i.test(u)) return u;
  return 'https://' + u;
}
function harOf(pkts){
  const stamp = new Date().toISOString();
  return JSON.stringify({
    log:{
      version:'1.2',
      creator:{ name:'NetLens', version:'ui-prototype v3.17' },
      comment:'原型导出：仅含元数据与请求行，不含载荷与凭据',
      entries: pkts.map(p => ({
        startedDateTime: stamp, time: 0,
        request:{ method:(p.method && p.method !== '—') ? p.method : 'GET', url: absUrl(p), httpVersion: p.proto,
          headers:[], queryString:[], cookies:[], headersSize:-1, bodySize:-1 },
        response:{ status:0, statusText: p.status, httpVersion: p.proto, headers:[], cookies:[],
          content:{ size: p.len, mimeType:'application/octet-stream' }, redirectURL:'', headersSize:-1, bodySize: p.len },
        cache:{}, timings:{ send:0, wait:0, receive:0 },
        comment:'#' + p.seq + ' ' + appOf(p).name + ' ' + (OWNER_LABEL[p.owner] || p.owner) + (p.bookmark ? ' · 已加书签' : '')
      }))
    }
  }, null, 2);
}
function diagSnapshot(){
  const list = workPkts();
  const owned = list.filter(p => p.owner === 'exact' || p.owner === 'high').length;
  return JSON.stringify({
    generatedAt: new Date().toISOString(),
    platform: state.platform,
    channel: state.captureMode,
    window:{ width: window.innerWidth, height: window.innerHeight },
    totals:{ packets: list.length, owned: owned, unknown: list.filter(p => p.owner === 'unknown').length,
      late: list.filter(p => p.late).length, blocked: list.filter(p => p.status === 'blocked').length },
    metrics: METRICS.map(m => ({ name:m.k, value:m.v, note:m.s })),
    packets: list.map(p => ({ seq:p.seq, time:p.time, app:appOf(p).name, proto:p.proto, src:p.src, dst:p.dst, len:p.len, owner:p.owner, late:p.late, status:p.status }))
  }, null, 2);
}
function downloadText(name, text, mime){
  try {
    const blob = new Blob([text], { type:(mime || 'application/json') + ';charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url; a.download = name;
    document.body.appendChild(a); a.click(); document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 0);
    toast('已导出 ' + name + '（' + text.length + ' 字节 · 本地生成，不含载荷与凭据）');
    return true;
  } catch (e){
    toast('浏览器阻止了下载：请在新窗口打开原型后重试');
    return false;
  }
}

/* v3.17：面板表格 → 纯文本（复制 / 导出共用，压掉多余空行） */
function tidyText(el){
  return String((el && (el.innerText || el.textContent)) || '')
    .replace(/[ \t]+\n/g, '\n').replace(/\n{3,}/g, '\n\n').trim();
}

/* v3.21：选择本地文本文件（导入发送方案 / 会话 JSON 共用；浏览器直接读，不上传服务器） */
function pickTextFile(accept, onText){
  let input = null;
  try {
    input = document.createElement('input');
    input.type = 'file';
    input.accept = accept || '.json,application/json';
    input.style.position = 'fixed';
    input.style.left = '-9999px';
    input.onchange = () => {
      const file = input.files && input.files[0];
      if (!file){ cleanup(); return; }
      const reader = new FileReader();
      reader.onload = () => { cleanup(); onText(String(reader.result || ''), file.name); };
      reader.onerror = () => { cleanup(); toast('读取文件失败：' + file.name, 'error'); };
      reader.readAsText(file);
    };
    document.body.appendChild(input);
    input.click();
  } catch (e){
    cleanup();
    toast('浏览器无法打开文件选择器：请检查原型是否在普通窗口中打开', 'error');
  }
  function cleanup(){
    try { if (input && input.parentNode) input.parentNode.removeChild(input); } catch (e) {}
  }
}

/* v3.21：发送器 / HTTP 发送器发出的包追加到列表尾部（序号接在已捕获最后一条之后 +1，状态 sent） */
function appendSentPacket(fields){
  const f = fields || {};
  const last = PACKETS.length ? PACKETS[PACKETS.length - 1] : null;
  const maxSeq = PACKETS.reduce((m, p) => Math.max(m, p.seq || 0), 0);
  const localIp = (state.captureMode === 'web') ? '127.0.0.1' : (typeof curNic === 'function' && curNic() ? curNic().ipv4 : '10.0.2.15');
  const pkt = {
    seq:maxSeq + 1,
    time:(typeof engineNextTime === 'function') ? engineNextTime() : clockNow(),
    app:f.app !== undefined ? f.app : null,
    proto:f.proto || 'TLS 1.3',
    stack:f.stack || (f.proto === 'UDP' ? 'UDP → 数据报' : f.proto === 'HTTP/1.1' ? 'TCP → HTTP/1.1' : 'TCP → TLS 1.3'),
    src:f.src || (localIp + ':' + (52000 + Math.floor(Math.random() * 900))),
    dst:f.dst || 'echo.example.com:443',
    len:f.len || (64 + Math.floor(Math.random() * 400)),
    owner:f.owner || 'exact',
    late:false,
    method:f.method || 'POST',
    url:f.url || 'echo.example.com/send',
    dir:'out',
    status:f.status || 'sent',
    source:'sender'
  };
  PACKETS.push(pkt);
  return pkt;
}

/* 规则面板（拦截/修改/回复/重定向/转发 共用）：增删启停 + 导入导出 */
