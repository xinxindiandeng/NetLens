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
    return true;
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
function stTag(st){
  const s = PKT_STATUS[st] || PKT_STATUS.pass;
  return '<span class="stt ' + s.cls + '">' + s.label + '</span>';
}
function dispatchToast(msg){ toast(msg); }

/* 规则面板（拦截/修改/回复/重定向/转发 共用）：增删启停 + 导入导出 */
