/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 网卡工作台分析层（v3.7，对齐 easytshark）：包分类 / 通信会话聚合 / 统计分析 / 进程聚合
 * 纯函数：不读 state、不改入参，页面渲染与 tests/channels.check.js 共用同一份实现 */

/* 种子 IP → 国家/归属地。正式实现由 GeoIP 离线库解析（§29.12 地址与地理库面板） */
const NIC_GEO = {
  '10.0.2.15':     { cc:'LAN', country:'局域网', region:'本机 · 私有地址' },
  '10.0.2.20':     { cc:'LAN', country:'局域网', region:'私有地址' },
  '192.168.1.20':  { cc:'LAN', country:'局域网', region:'私有地址' },
  '224.0.0.251':   { cc:'MC',  country:'组播',   region:'mDNS 组播段' },
  '52.112.0.18':   { cc:'US',  country:'美国',   region:'Microsoft Azure' },
  '101.91.37.22':  { cc:'CN',  country:'中国',   region:'腾讯云 · 上海' },
  '203.119.130.6': { cc:'CN',  country:'中国',   region:'阿里云 · 杭州' },
  '142.250.72.14': { cc:'US',  country:'美国',   region:'Google · Mountain View' },
  '142.250.72.30': { cc:'US',  country:'美国',   region:'Google · Mountain View' }
};
const NIC_GEO_EMPTY = { cc:'??', country:'未知', region:'未收录' };
function ipMeta(ip){ return NIC_GEO[ip] || NIC_GEO_EMPTY; }

/* 端点 "ip:port" → {ip,port}。ponytail: 只处理 IPv4:port；IPv6 需 [ip]:port 形式，接入 IPv6 抓包时再补 */
function parseEndpoint(ep){
  const s = String(ep || '');
  const i = s.lastIndexOf(':');
  if (i < 0) return { ip:s, port:'—' };
  return { ip:s.slice(0, i), port:s.slice(i + 1) };
}

/* 数据包分类子标签（easytshark：全部数据包 / ARP / ICMP / ICMPv6 + 会话协议族） */
const NIC_CATS = [
  ['all', '全部数据包'], ['arp', 'ARP'], ['icmp', 'ICMP'], ['icmpv6', 'ICMPv6'],
  ['tcp', 'TCP'], ['udp', 'UDP'], ['dns', 'DNS'], ['http', 'HTTP'], ['tls', 'TLS'], ['ssh', 'SSH']
];
/* 一个包可同时属于多个类别（TLS 包既在 TCP 也在 TLS） */
function nicCatsOf(p){
  const s = (p.proto + ' ' + (p.stack || '') + ' ' + (p.url || '')).toUpperCase();
  const out = [];
  if (/ARP/.test(s)) out.push('arp');
  if (/ICMPV6/.test(s)) out.push('icmpv6');
  else if (/ICMP/.test(s)) out.push('icmp');
  if (/TCP/.test(s)) out.push('tcp');
  if (/UDP/.test(s)) out.push('udp');
  if (/DNS/.test(s)) out.push('dns');            /* mDNS 归入 DNS */
  if (/HTTP/.test(s)) out.push('http');
  if (/TLS|SSL/.test(s)) out.push('tls');
  if (/SSH/.test(s)) out.push('ssh');
  return out;
}
function nicFilterCats(list, cat){
  return !cat || cat === 'all' ? list : list.filter(p => nicCatsOf(p).indexOf(cat) >= 0);
}
function nicTransport(p){
  const s = (p.proto + ' ' + (p.stack || '')).toUpperCase();
  if (/TCP/.test(s)) return 'TCP';
  if (/UDP/.test(s)) return 'UDP';
  return 'OTHER';
}
/* 会话级应用协议：取最具体的那一层（TLS 1.3 优先于 TCP） */
function nicMainProto(p){
  const s = String(p.proto || '').toUpperCase();
  if (/MDNS/.test(s)) return 'mDNS';
  if (/DNS/.test(s)) return 'DNS';
  if (/QUIC/.test(s)) return 'QUIC';
  if (/SSH/.test(s)) return 'SSH';
  if (/TLS|SSL/.test(s)) return 'TLS';
  if (/HTTP/.test(s)) return 'HTTP';
  if (/ARP/.test(s)) return 'ARP';
  if (/ICMP/.test(s)) return 'ICMP';
  return nicTransport(p);
}
/* 从 URL/信息列里取域名：'api.x.com/v1' → 'api.x.com'；裸 IP:Port 返回空（网卡只能看到地址） */
function urlHost(url){
  const s = String(url || '');
  if (s.indexOf('CONNECT ') === 0) return '';
  const host = s.replace(/^[a-z]+:\/\//i, '').split('/')[0].split(':')[0];
  if (/^\d{1,3}(\.\d{1,3}){3}$/.test(host)) return '';   /* 裸 IP 不是域名 */
  return /^[a-z0-9-]+(\.[a-z0-9-]+)+$/i.test(host) ? host : '';
}
/* 时间 '21:04:11.902' → 当日毫秒。ponytail: 只解析 H:m:s.ms（种子格式），跨天会话需带日期再改 */
function timeMs(t){
  const m = /^(\d{1,2}):(\d{2}):(\d{2})(?:\.(\d+))?$/.exec(String(t || ''));
  if (!m) return 0;
  return ((+m[1]) * 3600 + (+m[2]) * 60 + (+m[3])) * 1000 + Number('0.' + (m[4] || '0')) * 1000;
}
function durationText(start, end){
  const d = Math.abs(timeMs(end) - timeMs(start));
  return d >= 1000 ? (d / 1000).toFixed(1) + ' s' : Math.round(d) + ' ms';
}

/* 通信会话聚合：同传输层 + 同一对端点（不分方向）算一条会话，方向由起止端口隐含 */
function flowKey(p){
  const a = parseEndpoint(p.src), b = parseEndpoint(p.dst);
  const pair = [a.ip + ':' + a.port, b.ip + ':' + b.port].sort();
  return nicTransport(p) + '|' + pair.join('|');
}
function nicFlows(list){
  const map = new Map();
  list.forEach(p => {
    const k = flowKey(p);
    const a = parseEndpoint(p.src), b = parseEndpoint(p.dst);
    let f = map.get(k);
    if (!f){
      f = {
        key:k, transport:nicTransport(p), ip1:a.ip, port1:a.port, ip2:b.ip, port2:b.port,
        app:p.app || null, start:p.time, end:p.time, packets:0, bytes:0,
        protocols:[], domains:[], cats:[], seqs:[]
      };
      map.set(k, f);
    }
    f.packets += 1; f.bytes += p.len; f.seqs.push(p.seq);
    if (p.time < f.start) f.start = p.time;
    if (p.time > f.end) f.end = p.time;
    if (f.protocols.indexOf(p.proto) < 0) f.protocols.push(p.proto);
    const host = urlHost(p.url);
    if (host && f.domains.indexOf(host) < 0) f.domains.push(host);
    nicCatsOf(p).forEach(c => { if (c !== 'all' && f.cats.indexOf(c) < 0) f.cats.push(c); });
  });
  const rows = Array.from(map.values());
  rows.forEach(f => {
    /* 会话协议取最具体的那个：TLS/SSH/QUIC > HTTP > 传输层 */
    const pref = ['TLS 1.3', 'TLS 1.2', 'HTTP/2', 'HTTP/1.1', 'WebSocket', 'QUIC', 'SSH', 'mDNS', 'DNS', 'ARP', 'ICMP'];
    f.proto = pref.find(x => f.protocols.indexOf(x) >= 0) || f.protocols[0] || f.transport;
    f.version = /^TLS/.test(f.proto) ? 'TLS ' + f.proto.split(' ')[1] : 'IPv4';
    f.duration = durationText(f.start, f.end);
  });
  return rows.sort((x, y) => (x.start < y.start ? -1 : x.start > y.start ? 1 : 0));
}
function nicFlowFilter(flows, cat){
  return !cat || cat === 'all' ? flows : flows.filter(f => f.cats.indexOf(cat) >= 0);
}

/* 统计分析：dim = ip（源 IP）| protocol（应用协议）| country（对端国家） */
function nicStats(dim, list){
  const map = new Map();
  const add = (key, label, p) => {
    let r = map.get(key);
    if (!r){ r = { key, label, packets:0, bytes:0, pct:0 }; map.set(key, r); }
    r.packets += 1; r.bytes += p.len;
  };
  list.forEach(p => {
    if (dim === 'protocol'){
      const c = nicMainProto(p);
      add(c, c, p);
    } else if (dim === 'country'){
      const a = ipMeta(parseEndpoint(p.src).ip), b = ipMeta(parseEndpoint(p.dst).ip);
      const g = (a.cc !== 'LAN' && a.cc !== 'MC') ? a : b;   /* 取对端国家，本机/组播不算来源国 */
      add(g.cc, g.country + '（' + g.cc + '）', p);
    } else {
      const ip = parseEndpoint(p.src).ip;
      add(ip, ip, p);
    }
  });
  const rows = Array.from(map.values()).sort((x, y) => y.bytes - x.bytes);
  const total = rows.reduce((s, r) => s + r.bytes, 0) || 1;
  rows.forEach(r => { r.pct = Math.round(r.bytes / total * 1000) / 10; });
  return rows;
}

/* v3.12：easytshark 左侧分组导航（分类逻辑）——数据包 / 通信会话 / 进程分析 / 统计分析。
 * 数据包组只放帧类别；协议会话放通信会话组；统计维度放统计分析组；进程分析单独一组。 */
const NIC_NAV = [
  { key:'packet', title:'数据包', items:[
    { view:'packet', tab:'all', label:'全部数据包' },
    { view:'packet', tab:'arp', label:'ARP 数据包' },
    { view:'packet', tab:'icmp', label:'ICMP 数据包' },
    { view:'packet', tab:'icmpv6', label:'ICMPv6 数据包' }
  ]},
  { key:'flow', title:'通信会话', items:[
    { view:'flow', tab:'tcp', label:'TCP 会话' },
    { view:'flow', tab:'udp', label:'UDP 会话' },
    { view:'flow', tab:'dns', label:'DNS 会话' },
    { view:'flow', tab:'http', label:'HTTP 会话' },
    { view:'flow', tab:'tls', label:'SSL/TLS 会话' },
    { view:'flow', tab:'ssh', label:'SSH 会话' }
  ]},
  { key:'process', title:'进程分析', items:[
    { view:'process', tab:'all', label:'进程分析' }
  ]},
  { key:'stats', title:'统计分析', items:[
    { view:'stats', tab:'ip', label:'IP 统计' },
    { view:'stats', tab:'protocol', label:'协议统计' },
    { view:'stats', tab:'country', label:'国家统计' }
  ]}
];

/* v3.12：过滤表达式（easytshark 风格，简化为纯函数）——
 * 支持协议 / 类别关键字（tcp、udp、dns、tls/ssl、http、arp、icmp、icmpv6、ssh、quic）、
 * 字段比较（tcp.port == 443 / udp.port == 53 / port == 443 / ip.addr == 10.0.2.15 / ip.src == … / ip.dst == … /
 * host contains api.weixin.qq.com）与自由文本（协议 / 地址 / 域名 / 进程名 / 归属地），多条件用 && / and 连接。
 * 空表达式或无法识别时按自由文本匹配（不抛错、不丢包）。 */
function nicExprTerm(p, term){
  const t = String(term || '').trim().toLowerCase();
  if (!t) return true;
  const a = parseEndpoint(p.src), b = parseEndpoint(p.dst);
  const proto = (p.proto + ' ' + (p.stack || '')).toLowerCase();
  let m;
  if ((m = /^(tcp|udp)\.port\s*==?\s*(\d+)$/.exec(t))){
    return (m[1] === 'tcp' ? /tcp/.test(proto) : /udp/.test(proto)) && (a.port === m[2] || b.port === m[2]);
  }
  if ((m = /^port\s*==?\s*(\d+)$/.exec(t))) return a.port === m[1] || b.port === m[1];
  if ((m = /^ip\.(src|dst)?\s*==?\s*([0-9.]+)$/.exec(t))){
    return m[1] === 'src' ? a.ip === m[2] : m[1] === 'dst' ? b.ip === m[2] : (a.ip === m[2] || b.ip === m[2]);
  }
  if ((m = /^host\s+contains\s+(.+)$/.exec(t))){
    const kw = m[1].replace(/^["']|["']$/g, '');
    return (urlHost(p.url) + ' ' + p.url).toLowerCase().indexOf(kw) >= 0;
  }
  const cat = t === 'ssl' ? 'tls' : t;
  if (NIC_CATS.some(c => c[0] === cat)) return nicCatsOf(p).indexOf(cat) >= 0 || nicMainProto(p).toLowerCase() === cat;
  if (t === 'quic') return /quic/.test(proto);
  const geoA = NIC_GEO[a.ip], geoB = NIC_GEO[b.ip];
  const app = p.app && APP_BY_ID[p.app] ? APP_BY_ID[p.app].name : '未知';
  const hay = (p.proto + ' ' + p.stack + ' ' + p.src + ' ' + p.dst + ' ' + p.url + ' ' + app + ' '
    + (geoA ? geoA.region + ' ' + geoA.country : '') + ' ' + (geoB ? geoB.region + ' ' + geoB.country : '')).toLowerCase();
  return hay.indexOf(t) >= 0;
}
function nicExprMatch(p, q){
  const expr = String(q || '').trim().toLowerCase();
  if (!expr) return true;
  return expr.split(/\s+(?:&&|and)\s+/).filter(Boolean).every(part => nicExprTerm(p, part));
}
function nicQueryFilter(list, q){
  if (!String(q || '').trim()) return list;
  return list.filter(p => nicExprMatch(p, q));
}
/* v3.12：分页切片（只影响显示，不改数据与序号） */
function nicPageSlice(list, page, size){
  const per = size > 0 ? size : 100;
  const pages = Math.max(1, Math.ceil(list.length / per));
  const p = Math.min(Math.max(1, page || 1), pages);
  return { rows:list.slice((p - 1) * per, p * per), page:p, pages:pages, total:list.length, per:per };
}

/* 进程分析：进程名 + 可执行文件路径 + 会话数（路径来自 §21 归属证据，原型为常量表） */
const NIC_PROC_PATH = {
  chrome:'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
  wechat:'C:\\Program Files\\Tencent\\WeChat\\WeChat.exe',
  dingtalk:'C:\\Program Files\\DingDing\\DingTalk.exe',
  terminal:'C:\\Windows\\System32\\OpenSSH\\ssh.exe',
  updater:'C:\\Windows\\System32\\svchost.exe'
};
function procPath(id){ return NIC_PROC_PATH[id] || '—'; }
function nicProcesses(list){
  const map = new Map();
  list.forEach(p => {
    const id = p.app || 'unknown';
    let r = map.get(id);
    if (!r){ r = { id, packets:0, bytes:0, flows:0, protos:[], seqs:[] }; map.set(id, r); }
    r.packets += 1; r.bytes += p.len; r.seqs.push(p.seq);
    const mp = nicMainProto(p);
    if (r.protos.indexOf(mp) < 0) r.protos.push(mp);
  });
  nicFlows(list).forEach(f => {
    const r = map.get(f.app || 'unknown');
    if (r) r.flows += 1;
  });
  return Array.from(map.values()).sort((a, b) => b.packets - a.packets);
}
