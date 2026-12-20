/* 应用 / Web 通道事务分析（v3.8）：请求分类 / 应用会话 / 域名会话 / 统计分析 / 拦截改写队列
 * 参考：应用 = FatbeansCreater（按进程归属 + 拦截改写），Web = Reqable（按域名 + 解密状态）。
 * 纯函数：不读 state、不改入参，页面渲染与 tests/channels.check.js 共用同一份实现。
 * 复用 nic-analysis.js 的 urlHost / timeMs（同一全局作用域按加载顺序共享）。 */

/* URL → 域名。Web 通道带 scheme；应用通道多为 host/path，裸 IP:Port 原样保留（进程能看到地址） */
function pktHost(p){
  const s = String(p.url || '');
  if (s.indexOf('CONNECT ') === 0) return s.slice(8).split('（')[0].split(':')[0];
  const h = urlHost(s);
  if (h) return h;
  /* 应用通道常只有 host/path：首段即主机；裸 IP:Port 去掉端口，主机列只放地址 */
  return (s.split('/')[0] || '—').replace(/^(\d{1,3}(?:\.\d{1,3}){3}):\d+$/, '$1');
}
/* URL → 路径（含查询串）；纯主机/地址没有路径时给 '/' */
function pktPath(p){
  const s = String(p.url || '');
  if (s.indexOf('CONNECT ') === 0) return '（隧道，未解密）';
  const stripped = s.replace(/^[a-z]+:\/\//i, '');
  const i = stripped.indexOf('/');
  return i < 0 ? '/' : stripped.slice(i);
}
/* Web 通道的加密状态：代理能拿到明文才算已解密，CONNECT 只留隧道元数据 */
function txnCrypto(p){
  const s = String(p.url || '');
  if (s.indexOf('CONNECT ') === 0) return { key:'tunnel', label:'隧道' };
  if (/^(https|wss):/i.test(s)) return { key:'dec', label:'已解密' };
  return { key:'clear', label:'明文' };
}

/* 请求分类（子标签）。一个请求可同时命中多个类别 */
function txnCats(p){
  const s = (p.proto + ' ' + (p.stack || '') + ' ' + (p.url || '')).toUpperCase();
  const out = [];
  if (/HTTP\/1/.test(s)) out.push('http1');
  if (/HTTP\/2/.test(s)) out.push('http2');
  if (/HTTP/.test(s)) out.push('http');
  if (/TLS|SSL/.test(s) || /HTTPS:/.test(s)) out.push('https');
  if (/WEBSOCKET|WSS:/.test(s)) out.push('ws');
  if (String(p.url).indexOf('CONNECT ') === 0) out.push('tunnel');
  if (p.status === 'blocked') out.push('blocked');
  if (p.status === 'modified') out.push('modified');
  return out;
}
function txnFilter(mode, list, cat){
  if (!cat || cat === 'all') return list;
  if (mode === 'app' && (cat === 'running' || cat === 'other')){
    return list.filter(p => (appOf(p).running ? 'running' : 'other') === cat);
  }
  if (mode === 'web' && (cat === 'dec' || cat === 'tunnel')){
    return list.filter(p => txnCrypto(p).key === cat);
  }
  return list.filter(p => txnCats(p).indexOf(cat) >= 0);
}

/* 会话聚合：应用 = 按进程，Web = 按域名 */
const OWNER_RANK = ['exact', 'high', 'inferred', 'unknown'];
function bestOwner(owners){
  return OWNER_RANK.find(o => owners[o]) || 'unknown';
}
function txnGroups(mode, list){
  const map = new Map();
  list.forEach(p => {
    const key = mode === 'app' ? (p.app || 'unknown') : pktHost(p);
    let g = map.get(key);
    if (!g){
      g = {
        key, mode, reqs:0, bytes:0, hosts:[], protos:[], owners:{}, statuses:{}, first:p.time, last:p.time, crypto:null
      };
      map.set(key, g);
    }
    g.reqs += 1; g.bytes += p.len;
    const h = pktHost(p);
    if (g.hosts.indexOf(h) < 0) g.hosts.push(h);
    if (g.protos.indexOf(p.proto) < 0) g.protos.push(p.proto);
    g.owners[p.owner] = (g.owners[p.owner] || 0) + 1;
    g.statuses[p.status] = (g.statuses[p.status] || 0) + 1;
    if (p.time < g.first) g.first = p.time;
    if (p.time > g.last) g.last = p.time;
    const c = txnCrypto(p).key;
    if (!g.crypto || (c === 'tunnel' && g.crypto !== 'tunnel')) g.crypto = c;
  });
  return Array.from(map.values()).sort((a, b) => b.reqs - a.reqs);
}

/* 统计分析：dim = app（进程）| host（域名）| status（处理结果）| proto | method；占比按请求数 */
const TXN_STAT_DIM = { app:'应用', host:'域名', status:'处理结果', proto:'协议', method:'方法' };
function txnStats(dim, list){
  const map = new Map();
  list.forEach(p => {
    let key, label;
    if (dim === 'app'){ const a = appOf(p); key = a.id; label = a.name; }
    else if (dim === 'host'){ key = pktHost(p); label = key; }
    else if (dim === 'status'){ key = p.status; label = (PKT_STATUS[p.status] || {}).label || p.status; }
    else if (dim === 'method'){ key = p.method; label = p.method === '—' ? '无方法' : p.method; }
    else { key = p.proto; label = p.proto; }
    let r = map.get(key);
    if (!r){ r = { key, label, reqs:0, bytes:0, pct:0 }; map.set(key, r); }
    r.reqs += 1; r.bytes += p.len;
  });
  const rows = Array.from(map.values()).sort((x, y) => y.reqs - x.reqs);
  const total = rows.reduce((s, r) => s + r.reqs, 0) || 1;
  rows.forEach(r => { r.pct = Math.round(r.reqs / total * 1000) / 10; });
  return rows;
}

/* 拦截 / 断点改写队列：只列非「放行」的事务（已拦截 / 已修改 / 已发送） */
function txnBlock(list){ return list.filter(p => p.status !== 'pass'); }
