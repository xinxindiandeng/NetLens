/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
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

/* =========================================================================
 * v3.13：应用 / Web 工作台对齐网卡（easytshark 风格）
 * 左侧分组导航（请求分类 / 会话 / 统计分析 / 拦截改写）+ 过滤表达式 + 分页
 * ========================================================================= */
const TXN_NAV = {
  app:[
    { key:'req', title:'请求分类', items:[
      { view:'req', tab:'all', label:'全部请求' },
      { view:'req', tab:'http', label:'HTTP' },
      { view:'req', tab:'https', label:'HTTPS' },
      { view:'req', tab:'ws', label:'WebSocket' },
      { view:'req', tab:'blocked', label:'已拦截' },
      { view:'req', tab:'modified', label:'已修改' }
    ]},
    { key:'group', title:'应用会话', items:[
      { view:'group', tab:'all', label:'全部应用' },
      { view:'group', tab:'running', label:'运行中' },
      { view:'group', tab:'other', label:'其他应用' }
    ]},
    { key:'stats', title:'统计分析', items:[
      { view:'stats', tab:'app', label:'按应用' },
      { view:'stats', tab:'host', label:'按域名' },
      { view:'stats', tab:'status', label:'按处理结果' },
      { view:'stats', tab:'proto', label:'按协议' }
    ]},
    { key:'block', title:'拦截改写', items:[
      { view:'block', tab:'all', label:'拦截改写队列' }
    ]}
  ],
  web:[
    { key:'req', title:'请求分类', items:[
      { view:'req', tab:'all', label:'全部请求' },
      { view:'req', tab:'http1', label:'HTTP/1.1' },
      { view:'req', tab:'http2', label:'HTTP/2' },
      { view:'req', tab:'ws', label:'WebSocket' },
      { view:'req', tab:'tunnel', label:'隧道' },
      { view:'req', tab:'blocked', label:'已拦截' }
    ]},
    { key:'group', title:'域名会话', items:[
      { view:'group', tab:'all', label:'全部域名' },
      { view:'group', tab:'dec', label:'已解密' },
      { view:'group', tab:'tunnel', label:'隧道' }
    ]},
    { key:'stats', title:'统计分析', items:[
      { view:'stats', tab:'host', label:'按域名' },
      { view:'stats', tab:'status', label:'按处理结果' },
      { view:'stats', tab:'method', label:'按方法' },
      { view:'stats', tab:'proto', label:'按协议' }
    ]},
    { key:'block', title:'断点改写', items:[
      { view:'block', tab:'all', label:'断点改写队列' }
    ]}
  ]
};

/* 过滤表达式（与网卡过滤条同风格，纯函数）——
 * 支持 method == POST / status == blocked / proto == HTTP/2 / host contains X / host == X /
 * path contains X / url contains X / app == chrome / process contains weixin / pid == 7312 /
 * owner == exact / len >= 1000；关键字 get、post、http、https、ws、tunnel、blocked、modified 等；
 * 多条件用 && / and 连接；无法识别时按自由文本匹配（不抛错、不丢包）。 */
function txnExprTerm(mode, p, term){
  const t = String(term || '').trim().toLowerCase();
  if (!t) return true;
  const app = p.app && APP_BY_ID[p.app] ? APP_BY_ID[p.app] : { id:'unknown', name:'未知', pid:0, path:'' };
  const host = pktHost(p), path = pktPath(p), url = String(p.url || '');
  const appText = (app.name + ' ' + app.id + ' ' + (app.pid || '')).toLowerCase();
  let m;
  if ((m = /^method\s*==?\s*([a-z]+)$/.exec(t))) return String(p.method || '').toLowerCase() === m[1];
  if ((m = /^status\s*==?\s*(.+)$/.exec(t))){
    const map = { '放行':'pass', '正常放行':'pass', '已拦截':'blocked', '拦截':'blocked', '已修改':'modified', '修改':'modified', '已发送':'sent', '发送':'sent' };
    return p.status === (map[m[1]] || m[1]);
  }
  if ((m = /^(?:proto|protocol)\s*==?\s*(.+)$/.exec(t))){
    const want = m[1].replace(/\s+/g, '');
    return String(p.proto || '').toLowerCase().replace(/\s+/g, '') === want;
  }
  if ((m = /^host\s*(==|contains)\s*(.+)$/.exec(t))){
    const kw = m[2].replace(/^["']|["']$/g, '');
    return m[1] === '==' ? host.toLowerCase() === kw : host.toLowerCase().indexOf(kw) >= 0;
  }
  if ((m = /^(path|url)\s+contains\s+(.+)$/.exec(t))){
    const kw = m[2].replace(/^["']|["']$/g, '');
    return (m[1] === 'path' ? path : url).toLowerCase().indexOf(kw) >= 0;
  }
  if ((m = /^(?:app|process)\s*(==|contains)\s*(.+)$/.exec(t))){
    const kw = m[2].replace(/^["']|["']$/g, '');
    return m[1] === '==' ? (app.id.toLowerCase() === kw || app.name.toLowerCase() === kw) : appText.indexOf(kw) >= 0;
  }
  if ((m = /^pid\s*==?\s*(\d+)$/.exec(t))) return String(app.pid || '') === m[1];
  if ((m = /^owner\s*==?\s*([a-z]+)$/.exec(t))) return String(p.owner || '').toLowerCase() === m[1];
  if ((m = /^len\s*(>=|<=|>|<|==?)\s*(\d+)$/.exec(t))){
    const n = Number(m[2]), len = Number(p.len) || 0;
    return m[1] === '>' ? len > n : m[1] === '>=' ? len >= n : m[1] === '<' ? len < n : m[1] === '<=' ? len <= n : len === n;
  }
  /* 关键字：方法 / 状态 / 加密态 / 协议族 */
  if (/^(get|post|put|delete|head|options)$/.test(t)) return String(p.method || '').toLowerCase() === t;
  if (/^(http|https|http1|http2|ws|wss|websocket|tunnel|blocked|modified|pass|sent|dec|clear)$/.test(t)){
    const alias = (t === 'wss' || t === 'websocket') ? 'ws' : t;
    if (alias === 'dec' || alias === 'clear' || alias === 'tunnel') return txnCrypto(p).key === alias;
    if (alias === 'blocked' || alias === 'modified' || alias === 'pass' || alias === 'sent') return p.status === alias;
    return txnCats(p).indexOf(alias) >= 0;
  }
  /* 自由文本 */
  const hay = (appText + ' ' + (app.path || '') + ' ' + host + ' ' + path + ' ' + url + ' ' + (p.method || '') + ' '
    + (p.proto || '') + ' ' + (p.status || '') + ' ' + (p.owner || '')).toLowerCase();
  return hay.indexOf(t) >= 0;
}
function txnExprMatch(mode, p, q){
  const expr = String(q || '').trim().toLowerCase();
  if (!expr) return true;
  return expr.split(/\s+(?:&&|and)\s+/).filter(Boolean).every(part => txnExprTerm(mode, p, part));
}
function txnQueryFilter(mode, list, q){
  if (!String(q || '').trim()) return list;
  return list.filter(p => txnExprMatch(mode, p, q));
}
