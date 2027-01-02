/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.22）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 协议族与协议自适应能力：协议上下文、按协议的工具集、分层统计、端点、专家信息
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */

/* 协议族：决定工具箱显示哪组工具、功能坞页脚显示什么上下文（§28.2） */
const PROTO_FAMILIES = [
  { id:'link',   name:'链路/ARP',   chips:['Ethernet','VLAN','ARP'] },
  { id:'ip',     name:'IP/ICMP',    chips:['IPv4','IPv6','ICMP','ICMPv6'] },
  { id:'tcpudp', name:'TCP/UDP',    chips:['TCP','UDP','SCTP','SSH'] },
  { id:'dns',    name:'DNS',        chips:['DNS','mDNS','DoH'] },
  { id:'tls',    name:'TLS',        chips:['TLS 1.3','证书','SNI'] },
  { id:'http',   name:'HTTP',       chips:['HTTP/1.1','HTTP/2','SSE'] },
  { id:'ws',     name:'WebSocket',  chips:['WS','WSS'] },
  { id:'quic',   name:'QUIC/HTTP3', chips:['QUIC','HTTP/3'] },
  { id:'rpc',    name:'RPC',        chips:['gRPC','Protobuf','JSON-RPC'] },
  { id:'custom', name:'自定义/私有', chips:['TCP 明文','UDP 私有','脚本解码'] }
];
const FAMILY_BY_ID = {};
PROTO_FAMILIES.forEach(f => { FAMILY_BY_ID[f.id] = f; });

/* 从当前选中包推断协议族；state.protoFocus 可手动覆盖（auto = 跟随选中包） */
function protoFamilyOf(pkt){
  const s = pkt ? ((pkt.stack || '') + ' ' + (pkt.proto || '')) : '';
  if (/ARP/i.test(s)) return 'link';
  if (/ICMP/i.test(s)) return 'ip';
  if (/mDNS|DNS/i.test(s)) return 'dns';
  if (/QUIC|HTTP\/3/i.test(s)) return 'quic';
  if (/WS|WebSocket/i.test(s)) return 'ws';
  if (/gRPC|Protobuf|RPC/i.test(s)) return 'rpc';
  if (/TLS|SSL/i.test(s)) return (pkt && pkt.method && pkt.method !== '—') ? 'http' : 'tls';
  if (/SSH/i.test(s)) return 'tcpudp';
  if (/TCP/i.test(s)) return 'tcpudp';
  if (/UDP/i.test(s)) return 'dns';
  if (/HTTP/i.test(s)) return 'http';
  return 'custom';
}
function curPkt(){ return PACKETS.find(p => p.seq === state.detailId) || PACKETS[0]; }
function curProtoFamily(){
  if (state.protoFocus && state.protoFocus !== 'auto') return state.protoFocus;
  return protoFamilyOf(curPkt());
}

/* 每个协议族的工具集（只列真正与协议相关的，不再一律是 Web 编解码） */
const PROTO_TOOLSETS = {
  link: [
    { id:'oui',      name:'MAC OUI 厂商', hint:'输入 MAC 前缀（如 A4:B1:C1）查询厂商与设备类型' },
    { id:'vlan',     name:'VLAN 标签解析', hint:'输入 802.1Q TCI（十进制或 0x…），拆 PCP/DEI/VID' },
    { id:'ethertype',name:'EtherType 查询', hint:'输入 0x0800 / 0x86DD / 0x8100 查协议名' },
    { id:'arp',      name:'ARP 报文解析', hint:'输入 ARP 载荷 Hex，解析操作码/发送方/目标' }
  ],
  ip: [
    { id:'ipv4',   name:'IPv4 头解析', hint:'输入 IPv4 头 Hex（≥20 B），解析 TTL/协议/分片/校验和' },
    { id:'subnet', name:'子网计算', hint:'输入 IP/掩码（如 192.168.1.24/24），得网络/广播/可用范围' },
    { id:'icmp',   name:'ICMP 类型码', hint:'输入 type/code（如 3/3），查含义与常见原因' },
    { id:'frag',   name:'分片偏移换算', hint:'输入 offset 字段值，换算字节偏移与是否首片' }
  ],
  tcpudp: [
    { id:'checksum', name:'TCP/UDP 校验和', hint:'输入载荷 Hex，计算反码和校验（含伪首部选项）' },
    { id:'port',     name:'端口服务查询', hint:'输入端口号（如 443），查服务名与常见用途' },
    { id:'seq',      name:'序列号分析', hint:'输入相对序号与窗口，判断重传/乱序/零窗口' },
    { id:'rtt',      name:'RTT 估算', hint:'输入握手三段与 ACK 时间，估算 RTT 与重传超时' },
    { id:'stream',   name:'流重组视图', hint:'按 5 元组重组当前流（只读，不改包）' }
  ],
  dns: [
    { id:'dnstype', name:'记录类型解码', hint:'输入类型值（1 A / 28 AAAA / 16 TXT / 65 HTTPS…）' },
    { id:'dnsname', name:'域名编码', hint:'输入域名，输出 DNS 报文标签编码与长度' },
    { id:'doh',     name:'DoH 请求构造', hint:'生成 RFC 8484 GET/POST 示例（不发起请求）' },
    { id:'dnsflag', name:'标志位解析', hint:'输入 flags（如 0x8180），拆 QR/AA/TC/RD/RA/RCODE' }
  ],
  tls: [
    { id:'cert',   name:'证书解析', hint:'输入证书 Base64/PEM，解析主题/签发者/有效期/SAN' },
    { id:'sni',    name:'SNI 提取', hint:'输入 ClientHello Hex，提取 SNI、ALPN 与版本' },
    { id:'suite',  name:'密码套件查询', hint:'输入 0x1301 等套件号，查名称与安全性' },
    { id:'keylog', name:'密钥日志校验', hint:'粘贴 SSLKEYLOGFILE 行，校验格式（不回显密钥）' }
  ],
  http: [
    { id:'url',   name:'URL 解析/编解码', hint:'输入 URL，拆 scheme/host/path/query 并做百分号编解码' },
    { id:'jwt',   name:'JWT 解码', hint:'输入 token，解出 header/payload（仅本地，不校验签名）' },
    { id:'cookie',name:'Cookie 解析', hint:'输入 Cookie 头，拆键值与属性' },
    { id:'curl',  name:'生成 curl', hint:'把当前包转为 curl 命令（脱敏 Authorization）' },
    { id:'h2',    name:'HTTP/2 帧解析', hint:'输入帧头 Hex，解析类型/标志/流 ID/长度' }
  ],
  ws: [
    { id:'wsframe', name:'WS 帧解析', hint:'输入帧头 Hex，解析 FIN/opcode/MASK/长度' },
    { id:'wsmask',  name:'掩码还原', hint:'输入掩码与载荷 Hex，还原明文（客户端帧）' }
  ],
  quic: [
    { id:'quicver', name:'QUIC 版本', hint:'输入版本号（0x00000001 / 0x6b3343cf…）查草案/标准' },
    { id:'cid',     name:'连接 ID 解析', hint:'输入 CID Hex，拆长度与方向（源/目的）' }
  ],
  rpc: [
    { id:'pb',     name:'Protobuf 裸解码', hint:'输入 message Hex，按 varint/length 逐字段解码' },
    { id:'grpc',   name:'gRPC 帧解析', hint:'输入 5 字节前缀 + 载荷 Hex，解析压缩位与长度' },
    { id:'jsonrpc',name:'JSON-RPC 校验', hint:'输入报文，校验 method/id/params 结构' }
  ],
  custom: [
    { id:'hex',    name:'Hex ↔ 文本', hint:'任意字节与文本互转（编码自动回退）' },
    { id:'script', name:'脚本解码草稿', hint:'粘贴字段偏移表，生成只读解码脚本草稿（不执行）' }
  ]
};

/* 协议分层统计（Wireshark Protocol Hierarchy 语义；数字与演示包一致） */
const PROTO_TREE = [
  { name:'Frame',        layer:'链路', packets:1284, bytes:1843200, pct:100 },
  { name:'Ethernet II',  layer:'链路', packets:1284, bytes:1802400, pct:100 },
  { name:'IPv4',         layer:'网络', packets:1272, bytes:1762200, pct:99.1 },
  { name:'TCP',          layer:'传输', packets:1096, bytes:1584000, pct:85.4 },
  { name:'TLS 1.3',      layer:'表示', packets:842,  bytes:1204800, pct:65.6 },
  { name:'HTTP/2',       layer:'应用', packets:318,  bytes:412000,  pct:24.8 },
  { name:'UDP',          layer:'传输', packets:176,  bytes:178200,  pct:13.7 },
  { name:'QUIC',         layer:'应用', packets:96,   bytes:124800,  pct:7.5 },
  { name:'mDNS',         layer:'应用', packets:24,   bytes:3120,    pct:1.9 },
  { name:'ARP',          layer:'链路', packets:12,   bytes:720,     pct:0.9 }
];

/* 端点统计（Endpoints）：协议 / 地址 / 收发包与字节 */
const ENDPOINTS = [
  { addr:'142.250.72.14:443', proto:'TCP', pkts:428, bytes:612400, pct:33.2, kind:'ip' },
  { addr:'101.91.37.22:443',  proto:'TCP', pkts:286, bytes:402800, pct:21.9, kind:'ip' },
  { addr:'203.119.130.6:443', proto:'QUIC', pkts:96, bytes:124800, pct:6.8, kind:'ip' },
  { addr:'10.0.2.20:22',      proto:'TCP', pkts:64,  bytes:48200,  pct:2.6, kind:'ip' },
  { addr:'224.0.0.251:5353',  proto:'UDP', pkts:24,  bytes:3120,   pct:0.2, kind:'ip' },
  { addr:'10.0.2.15',         proto:'—',   pkts:906, bytes:1204800, pct:65.4, kind:'local' },
  { addr:'fe80::1c2:9dff',    proto:'—',   pkts:38,  bytes:9400,   pct:0.5, kind:'local' }
];

/* 专家信息（Expert Info）：级别 / 协议 / 说明 / 包号
 * v3.18：包号全部指向真实存在的包（v3.18 扩量后网卡 seq 1088~1235 + 3 条迟到包），点击行才能跳到包 */
/* v3.18：从扩量后的种子包中挑几条真实异常，补齐专家信息（避免只覆盖前 12 条种子） */
function buildExtraExperts(){
  const pick = (fn) => (SEED_PACKETS.find(fn) || {}).seq;
  const out = [];
  const blocked = pick(p => p.status === 'blocked' && p.proto === 'TLS 1.3');
  if (blocked) out.push({ lv:'error', proto:'TLS 1.3', seq:blocked, text:'拦截规则命中（blocked）：请求未发出，规则见功能坞「拦截器」' });
  const modified = pick(p => p.status === 'modified');
  if (modified) out.push({ lv:'warn', proto:'TLS', seq:modified, text:'请求头被改写（modified）：已重算长度并保留原始包' });
  const late = pick(p => p.late);
  if (late) out.push({ lv:'warn', proto:'TCP', seq:late, text:'迟到包：水位归并后追加尾部，序号未重排（A9）' });
  const ssh = pick(p => p.proto === 'SSH');
  if (ssh) out.push({ lv:'note', proto:'SSH', seq:ssh, text:'SSH 仅显示元数据：密钥交换后为密文，不做解密' });
  const icmp = pick(p => p.proto === 'ICMPv6');
  if (icmp) out.push({ lv:'note', proto:'ICMPv6', seq:icmp, text:'NDP 邻居请求：IPv6 局域网发现，可忽略' });
  return out;
}
const arpSeq = (SEED_PACKETS.find(p => p.proto === 'ARP') || {}).seq || 0;
const extraExperts = buildExtraExperts();
const EXPERTS = [
  { lv:'error', proto:'TCP',     seq:1038, text:'乱序到达：序号 1038 晚于 1042 交付，已按序号提交（A9）' },
  { lv:'warn',  proto:'TLS 1.2', seq:1037, text:'使用 TLS 1.2 与 RSA 密钥交换，建议升级 TLS 1.3' },
  { lv:'warn',  proto:'QUIC',    seq:1041, text:'UDP 443 未被解密：未配置 QUIC 密钥，仅显示元数据' },
  { lv:'note',  proto:'DNS',     seq:1044, text:'mDNS 组播查询：常见于局域网设备发现' },
  { lv:'note',  proto:'HTTP/2',  seq:1042, text:'响应头缺少 content-encoding，可能为明文压缩' },
  { lv:'error', proto:'TCP',     seq:1043, text:'请求被拦截规则命中（blocked），未发送至目标' },
  { lv:'warn',  proto:'ARP',     seq:arpSeq, text:'ARP 应答未经请求（gratuitous），建议核对网关 MAC' },
  ...extraExperts
];
const EXPERT_LABEL = { error:{ label:'错误', cls:'stt-blocked' }, warn:{ label:'警告', cls:'stt-mod' }, note:{ label:'提示', cls:'stt-sent' } };

/* 查询表（纯本地小表，正式实现由模块 Toolbox 提供完整库） */
const OUI_DB = { 'A4:B1:C1':'Intel Corporate', '50:EB:F6':'Realtek Semiconductor', '00:1A:2B':'Cisco Systems', '3C:5A:B4':'Google LLC', 'F0:18:98':'Apple, Inc.' };
const PORT_SERVICE = { 22:'SSH', 53:'DNS', 80:'HTTP', 123:'NTP', 443:'HTTPS/QUIC', 445:'SMB', 853:'DoT', 1883:'MQTT', 3306:'MySQL', 5353:'mDNS', 8080:'HTTP-Alt', 8443:'HTTPS-Alt' };
const DNS_TYPES = { 1:'A', 2:'NS', 5:'CNAME', 6:'SOA', 12:'PTR', 15:'MX', 16:'TXT', 28:'AAAA', 33:'SRV', 43:'DS', 46:'RRSIG', 64:'SVCB', 65:'HTTPS', 255:'ANY' };
const ICMP_TYPES = { '0/0':'Echo Reply', '3/0':'网络不可达', '3/1':'主机不可达', '3/3':'端口不可达', '8/0':'Echo Request', '11/0':'TTL 超时' };
const TLS_SUITES = { 0x1301:'TLS_AES_128_GCM_SHA256', 0x1302:'TLS_AES_256_GCM_SHA384', 0x1303:'TLS_CHACHA20_POLY1305_SHA256', 0xC02B:'TLS_ECDHE_ECDSA_AES128_GCM', 0xC02F:'TLS_ECDHE_RSA_AES128_GCM' };
const QUIC_VERSIONS = { '0x00000001':"QUIC v1（RFC 9000）", '0x6b3343cf':'QUIC v2（RFC 9369）', '0xff00001d':'IETF 草案 29' };

/* 工具共用的 Hex 字节切分（去空白与非十六进制字符，按 2 位一组） */
function toolHexBytes(q){ return (String(q).replace(/[^0-9a-fA-F]/g, '').match(/../g) || []).map(function (x) { return x.toLowerCase(); }); }

/* v3.17：curl 生成器抽成公共函数，工具箱与右键「复制为 curl」共用（授权头脱敏、不发起请求） */
function curlCommand(p){
  if (!p) return '';
  const url = /^https?:\/\//.test(p.url) ? p.url : 'https://' + p.url;
  const method = (p.method && p.method !== '—') ? p.method.toUpperCase() : 'GET';
  return 'curl -X ' + method + " '" + url + "' \\\n  -H 'User-Agent: NetLens' \\\n  -H 'Authorization: ***（脱敏）'（由当前包 #" + p.seq + ' 生成，不发起请求）';
}

/* 「带入当前包」的取值：优先取选中包的真实字段；包体 Hex 取前 64 字节，取不到给可运行的最小样例 */
function protoToolSample(id){
  const p = curPkt() || {};
  const url = String(p.url || '');
  const host = url.replace(/^https?:\/\//, '').split('/')[0].replace(/:\d+$/, '') || String(p.dst || '').replace(/:\d+$/, '');
  const port = (String(p.dst || '').match(/:(\d+)$/) || [])[1] || '443';
  const hex = (function (){
    try { return buildBytes(p).slice(0, 64).map(x => (x & 0xff).toString(16).padStart(2, '0')).join(''); }
    catch (e) { return ''; }
  })() || '4500003c0000400040060000';
  switch (id){
    case 'url': return /^https?:\/\//.test(url) ? url : 'https://' + host + (url.indexOf('/') >= 0 ? url.slice(url.indexOf('/')) : '/');
    case 'curl': return url;
    case 'port': return port;
    case 'dnsname': case 'doh': return host;
    case 'cookie': return 'sid=abc123; Path=/; HttpOnly';
    case 'jsonrpc': return '{"jsonrpc":"2.0","method":"ping","id":1}';
    case 'vlan': return '0x8100';
    case 'ethertype': return '0x0800';
    case 'oui': return 'A4:B1:C1';
    case 'subnet': return '192.168.1.24/24';
    case 'icmp': return '3/3';
    case 'dnstype': return '28';
    case 'suite': return '0x1301';
    case 'quicver': return '0x00000001';
    case 'jwt': return 'eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2ln';
    case 'frag': return '0';
    case 'seq': {
      /* v3.22：优先取当前选中包在其流中的相对序号与通告窗口（与 TCP 序列表同源），取不到回退样例 */
      const p = curPkt();
      const v = (p && typeof tcpSeqViewOf === 'function') ? tcpSeqViewOf(p) : null;
      if (v && v.cur >= 0 && v.rows[v.cur]) return v.rows[v.cur].relSeq + ' ' + v.rows[v.cur].win;
      return '1200 65535';
    }
    case 'rtt': return '12 34';
    case 'dnsflag': return '0x8180';
    case 'cert': return '-----BEGIN CERTIFICATE-----\nTmV0TGVuc0NlcnQ=\n-----END CERTIFICATE-----';
    case 'ipv4': return '4500003c1c4640004006b1e6c0a80101c0a80102';
    case 'arp': return '0001080006040001a4b1c10e7d22c0a80118000000000000c0a80101';
    /* 最小可解 ClientHello 扩展段：server_name(0x0000) + 列表长度 + 单个主机名 */
    case 'sni': return '16030100420100003e0303' + '00'.repeat(32) + '0000000e000c000009' + '6c6f63616c686f7374';
    case 'keylog': return 'CLIENT_RANDOM ' + 'a'.repeat(64) + ' ' + 'b'.repeat(64);
    case 'script': return '0:version 1:type 2:length';
    case 'hex': return url || 'NetLens';
    case 'arp': case 'ipv4': case 'checksum': case 'sni': case 'h2': case 'wsframe': case 'wsmask':
    case 'cid': case 'pb': case 'grpc': return hex;
    default: return '';
  }
}

/* 工具执行：只做能离线算的（其余给出可操作提示，不发网络请求） */
function runProtoTool(id){
  const q = (TOOL.input || '').trim();
  const need = () => { if (!q) throw new Error('请先在输入框填写内容'); };
  try {
    if (id === 'url'){
      const u = new URL(q.includes('://') ? q : 'https://' + q);
      return u.protocol + ' · ' + u.hostname + (u.port ? ':' + u.port : '') + ' · 路径 ' + u.pathname + ' · 参数 ' + (u.search ? u.search.slice(1) : '无')
        + '\n解码：' + decodeURIComponent(q);
    }
    if (id === 'jwt'){
      need();
      const p = q.split('.');
      if (p.length < 2) throw new Error('不是 JWT（缺少 . 分段）');
      const dec = (s) => JSON.stringify(JSON.parse(decodeURIComponent(escape(atob(s.replace(/-/g, '+').replace(/_/g, '/'))))));
      return 'header: ' + dec(p[0]) + '\npayload: ' + dec(p[1]) + '\n签名未校验（仅本地解码）';
    }
    if (id === 'port'){ need(); return (PORT_SERVICE[Number(q)] || '未知服务') + '（' + q + '）'; }
    if (id === 'dnstype'){ need(); return DNS_TYPES[Number(q)] || '未知类型（保留值）'; }
    if (id === 'icmp'){ need(); return ICMP_TYPES[q] || '未知 type/code'; }
    if (id === 'oui'){ need(); return OUI_DB[q.toUpperCase()] || '未收录厂商（需联网 OUI 库时另行下载，不默认联网）'; }
    if (id === 'suite'){ need(); return TLS_SUITES[Number(q)] || '未知密码套件'; }
    if (id === 'quicver'){ need(); return QUIC_VERSIONS[q.toLowerCase()] || '未知 QUIC 版本'; }
    if (id === 'ipv4'){
      need();
      const b = q.replace(/[^0-9a-fA-Fx]/g, '').replace(/^0x/i, '');
      if (b.length < 40) throw new Error('IPv4 头至少 20 字节（40 个 Hex 字符）');
      const ttl = parseInt(b.substr(16, 2), 16), proto = parseInt(b.substr(18, 2), 16);
      return 'TTL ' + ttl + ' · 上层协议 ' + (proto === 6 ? 'TCP' : proto === 17 ? 'UDP' : proto === 1 ? 'ICMP' : proto) + ' · 首部长度 ' + ((parseInt(b[1], 16) & 15) * 4) + ' B';
    }
    if (id === 'checksum'){
      need();
      const bytes = q.replace(/[^0-9a-fA-F]/g, '').match(/../g) || [];
      let sum = 0;
      for (let i = 0; i < bytes.length; i += 2) sum += (parseInt(bytes[i], 16) << 8) + (bytes[i + 1] ? parseInt(bytes[i + 1], 16) : 0);
      while (sum >> 16) sum = (sum & 0xffff) + (sum >> 16);
      return '反码和校验：0x' + ((~sum) & 0xffff).toString(16).toUpperCase().padStart(4, '0') + '（' + bytes.length + ' B，未含伪首部）';
    }
    if (id === 'subnet'){
      need();
      const m = q.match(/^(\d+\.\d+\.\d+\.\d+)(?:\/(\d+))?$/);
      if (!m) throw new Error('格式应为 IP/前缀，如 192.168.1.24/24');
      const bits = m[2] ? Number(m[2]) : 24;
      const ip = m[1].split('.').map(Number);
      const n = ((ip[0] << 24) | (ip[1] << 16) | (ip[2] << 8) | ip[3]) >>> 0;
      const mask = bits === 0 ? 0 : (0xffffffff << (32 - bits)) >>> 0;
      const net = (n & mask) >>> 0, bc = (net | (~mask >>> 0)) >>> 0;
      const f = (x) => [x >>> 24, (x >>> 16) & 255, (x >>> 8) & 255, x & 255].join('.');
      return '网络 ' + f(net) + ' / 广播 ' + f(bc) + ' / 可用 ' + (bits >= 31 ? 0 : Math.pow(2, 32 - bits) - 2) + ' 个地址';
    }
    if (id === 'vlan'){
      need();
      const tci = /^0x/i.test(q) ? parseInt(q, 16) : Number(q);
      if (isNaN(tci)) throw new Error('请输入十进制或 0x 开头的 TCI');
      return 'PCP ' + ((tci >> 13) & 7) + ' · DEI ' + ((tci >> 12) & 1) + ' · VID ' + (tci & 0xfff) + '（TPID 0x8100）';
    }
    if (id === 'ethertype'){
      need();
      const map = { '0x0800':'IPv4', '0x86dd':'IPv6', '0x8100':'802.1Q VLAN', '0x0806':'ARP', '0x8847':'MPLS', '0x8863':'PPPoE 发现', '0x8864':'PPPoE 会话' };
      const k = '0x' + q.replace(/^0x/i, '').toLowerCase().padStart(4, '0');
      return (map[k] || '未知 EtherType（按透传处理）') + '（' + k + '）';
    }
    if (id === 'arp'){
      need();
      const b = toolHexBytes(q);
      if (b.length < 28) throw new Error('ARP 载荷至少 28 字节');
      const mac = (o) => b.slice(o, o + 6).map(x => x.toUpperCase()).join(':');
      const ip = (o) => b.slice(o, o + 4).map(x => parseInt(x, 16)).join('.');
      const op = parseInt(b[6] + b[7], 16);
      return '操作 ' + op + '（' + (op === 1 ? '请求' : op === 2 ? '应答' : '未知') + '）· 发送方 ' + mac(8) + ' / ' + ip(14) + ' → 目标 ' + mac(18) + ' / ' + ip(24);
    }
    if (id === 'frag'){
      need();
      const off = Number(q);
      if (isNaN(off) || off < 0) throw new Error('请输入分片偏移字段值（0–8191）');
      return '字节偏移 ' + (off * 8) + ' B（' + (off === 0 ? '首片，含上层首部' : '非首片，不含上层首部') + '）；MF/DF 需看 flags 字段';
    }
    if (id === 'seq'){
      need();
      const m = q.match(/(-?\d+)[\s,;/]+(\d+)/);
      if (!m) throw new Error('格式：相对序号 窗口，如 1200 65535');
      const rel = Number(m[1]), win = Number(m[2]);
      const verdict = win === 0 ? '零窗口：对端缓冲满，等 Window Update'
        : rel < 0 ? '重复段（已收过）：按重传处理，不重复交付'
        : rel === 0 ? '恰好衔接：正常按序交付' : '跳跃 ' + rel + ' B：疑似丢包，等重传补齐';
      /* v3.22：附带当前选中包所在流的序列表摘要（与详情 / 协议树同一份模拟数据） */
      let flowNote = '';
      const p = curPkt();
      const view = (p && typeof tcpSeqViewOf === 'function') ? tcpSeqViewOf(p) : null;
      if (view && view.rows.length){
        const s = view.summary;
        flowNote = '\n当前流 ' + view.key + '：' + view.rows.length + ' 个 TCP 包（重传 ' + s.retrans + ' · 乱序 ' + s.ooo
          + ' · 零窗口 ' + s.zero + ' · 窗口更新 ' + s.winupd + '）';
      }
      return verdict + '（相对序号 ' + rel + '，窗口 ' + win + '）' + flowNote;
    }
    if (id === 'rtt'){
      need();
      const n = q.split(/[\s,;]+/).map(Number).filter(x => !isNaN(x));
      if (n.length < 2) throw new Error('格式：多个间隔（ms），如 12 34 28');
      const rtt = n.reduce((a, b) => a + b, 0) / n.length;
      const rto = Math.min(60000, Math.max(200, Math.round(rtt * 2 + 100)));
      return 'RTT 约 ' + rtt.toFixed(1) + ' ms · 参考 RTO ' + rto + ' ms（RTT×2+100，夹在 200 ms–60 s）';
    }
    if (id === 'stream'){
      const p = curPkt();
      if (!p) throw new Error('当前没有选中包');
      const rows = PACKETS.filter(x => (x.src === p.src && x.dst === p.dst) || (x.src === p.dst && x.dst === p.src));
      return '流 ' + p.src + ' ↔ ' + p.dst + '：' + rows.length + ' 个包' + (rows.length ? '（#' + rows.map(r => r.seq).join(' #') + '；只读重排视图，不改包、不重编号）' : '（暂无同流包）');
    }
    if (id === 'dnsname'){
      need();
      const labels = q.replace(/^\.+|\.+$/g, '').split('.').filter(Boolean);
      if (!labels.length) throw new Error('请输入域名');
      const total = labels.reduce((s, l) => s + l.length + 1, 0) + 1;
      return labels.map(l => '[' + l.length + ']' + l).join(' ') + ' 00 · 共 ' + total + ' 字节';
    }
    if (id === 'doh'){
      need();
      const b64 = typeof btoa === 'function' ? btoa(unescape(encodeURIComponent(q))) : q;
      return 'GET https://dns.example/dns-query?dns=' + b64.replace(/=+$/, '') + '\naccept: application/dns-message（RFC 8484，仅生成示例，不发起请求）';
    }
    if (id === 'dnsflag'){
      need();
      const f = parseInt(q.replace(/^0x/i, ''), 16);
      if (isNaN(f)) throw new Error('请输入 flags，如 0x8180');
      return 'QR ' + ((f >> 15) & 1) + ' · Opcode ' + ((f >> 11) & 15) + ' · AA ' + ((f >> 10) & 1) + ' · TC ' + ((f >> 9) & 1)
        + ' · RD ' + ((f >> 8) & 1) + ' · RA ' + ((f >> 7) & 1) + ' · RCODE ' + (f & 15);
    }
    if (id === 'cert'){
      need();
      const body = q.replace(/-----[^-]+-----/g, '').replace(/\s+/g, '');
      if (!body) throw new Error('请粘贴 PEM 或证书 Base64');
      const len = typeof atob === 'function' ? atob(body).length : Math.floor(body.length * 3 / 4);
      return '证书主体 ' + len + ' B · Base64 ' + body.length + ' 字符\n（原型只做结构确认；主题/签发者/SAN 需 ASN.1 解析，正式实现走 Modules.TShark）';
    }
    if (id === 'sni'){
      need();
      const hex = q.replace(/[^0-9a-fA-F]/g, '').toLowerCase();
      if (hex.length < 80) throw new Error('ClientHello 太短，至少 40 字节');
      for (let i = 0; i + 36 <= hex.length; i += 2){
        if (hex.substr(i, 4) !== '0000') continue;                       // 扩展类型 server_name(0)
        const nameType = parseInt(hex.substr(i + 12, 2), 16);
        const nameLen = parseInt(hex.substr(i + 14, 4), 16);
        if (nameType !== 0 || !nameLen || i + 18 + nameLen * 2 > hex.length) continue;
        let s = '';
        for (let j = 0; j < nameLen; j++) s += String.fromCharCode(parseInt(hex.substr(i + 18 + j * 2, 2), 16));
        if (/^[a-z0-9.-]+$/i.test(s)) return 'SNI：' + s;
      }
      throw new Error('未找到 SNI（确认贴的是 ClientHello 扩展段 Hex）');
    }
    if (id === 'keylog'){
      need();
      const m = q.trim().match(/^(CLIENT_RANDOM|RSA|SERVER_HANDSHAKE_TRAFFIC_SECRET|CLIENT_HANDSHAKE_TRAFFIC_SECRET)\s+([0-9a-f]{64})\s+([0-9a-f]+)$/i);
      if (!m) throw new Error('格式应为 <标签> <64 位 hex ClientRandom> <密钥 hex>');
      return '格式合法：' + m[1].toUpperCase() + ' · ClientRandom ' + m[2].slice(0, 8) + '…（其余脱敏，不回显密钥）';
    }
    if (id === 'cookie'){
      need();
      const parts = q.split(';').map(s => s.trim()).filter(Boolean);
      const attrs = parts.filter(s => !/=/.test(s));
      const kvs = parts.filter(s => /=/.test(s));
      return kvs.map(s => '· ' + s.split('=')[0].trim() + ' = ' + s.slice(s.indexOf('=') + 1).trim()).join('\n')
        + (attrs.length ? '\n属性：' + attrs.join(' / ') : '\n属性：无（会话级 Cookie）');
    }
    if (id === 'curl'){
      const p = curPkt();
      if (!p) throw new Error('当前没有选中包');
      return curlCommand(p);
    }
    if (id === 'h2'){
      need();
      const b = toolHexBytes(q);
      if (b.length < 9) throw new Error('HTTP/2 帧头固定 9 字节');
      const types = { 0:'DATA', 1:'HEADERS', 2:'PRIORITY', 3:'RST_STREAM', 4:'SETTINGS', 5:'PUSH_PROMISE', 6:'PING', 7:'GOAWAY', 8:'WINDOW_UPDATE', 9:'CONTINUATION' };
      const len = (parseInt(b[0], 16) << 16) | (parseInt(b[1], 16) << 8) | parseInt(b[2], 16);
      const type = parseInt(b[3], 16);
      const flags = b[4];
      const sid = ((parseInt(b[5], 16) & 0x7f) << 24) | (parseInt(b[6], 16) << 16) | (parseInt(b[7], 16) << 8) | parseInt(b[8], 16);
      return '长度 ' + len + ' · 类型 ' + (types[type] || type) + ' · 标志 0x' + flags + ' · 流 ID ' + sid;
    }
    if (id === 'wsframe'){
      need();
      const b = toolHexBytes(q);
      if (b.length < 2) throw new Error('WS 帧至少 2 字节');
      const b0 = parseInt(b[0], 16), b1 = parseInt(b[1], 16);
      const ops = { 0:'CONTINUATION', 1:'TEXT', 2:'BINARY', 8:'CLOSE', 9:'PING', 10:'PONG' };
      return 'FIN ' + ((b0 >> 7) & 1) + ' · RSV ' + ((b0 >> 4) & 7) + ' · opcode ' + (ops[b0 & 15] || (b0 & 15))
        + ' · MASK ' + ((b1 >> 7) & 1) + ' · 载荷长度 ' + (b1 & 0x7f) + ((b1 & 0x7f) === 126 ? '（后 2 字节扩展长度）' : (b1 & 0x7f) === 127 ? '（后 8 字节扩展长度）' : '');
    }
    if (id === 'wsmask'){
      need();
      const b = toolHexBytes(q);
      if (b.length < 5) throw new Error('需要 4 字节掩码 + 载荷');
      const mask = b.slice(0, 4).map(x => parseInt(x, 16));
      const body = b.slice(4).map(x => parseInt(x, 16));
      const out = body.map((x, i) => String.fromCharCode(x ^ mask[i % 4])).join('');
      return '还原 ' + body.length + ' 字节：' + out.replace(/[^\x20-\x7e]/g, '·');
    }
    if (id === 'cid'){
      need();
      const hex = q.replace(/[^0-9a-fA-F]/g, '');
      if (!hex) throw new Error('请输入 CID Hex');
      return '长度 ' + (hex.length / 2) + ' 字节 · ' + hex.toUpperCase() + '（QUIC 首字节高 2 位为长度标志：0x00 = 1 字节）';
    }
    if (id === 'pb'){
      need();
      const b = toolHexBytes(q);
      if (!b.length) throw new Error('请输入 Protobuf message Hex');
      const rows = [];
      let i = 0;
      while (i < b.length && rows.length < 24){
        const key = parseInt(b[i++], 16);
        const field = key >> 3, wire = key & 7;
        if (wire === 0){
          let val = 0, shift = 0, byte;
          do { byte = parseInt(b[i++] || '0', 16); val |= (byte & 0x7f) << shift; shift += 7; } while (byte & 0x80 && i < b.length);
          rows.push('#' + field + ' varint = ' + val);
        } else if (wire === 2){
          const len = parseInt(b[i++] || '0', 16);
          rows.push('#' + field + ' len=' + len + ' = ' + b.slice(i, i + len).join(''));
          i += len;
        } else if (wire === 5){ rows.push('#' + field + ' fixed32 = ' + b.slice(i, i + 4).join('')); i += 4; }
        else if (wire === 1){ rows.push('#' + field + ' fixed64 = ' + b.slice(i, i + 8).join('')); i += 8; }
        else { rows.push('#' + field + '（wire ' + wire + '，未支持）'); break; }
      }
      return rows.join('\n') || '空消息';
    }
    if (id === 'grpc'){
      need();
      const b = toolHexBytes(q);
      if (b.length < 5) throw new Error('gRPC 帧至少 5 字节前缀');
      const len = (parseInt(b[1], 16) << 24) | (parseInt(b[2], 16) << 16) | (parseInt(b[3], 16) << 8) | parseInt(b[4], 16);
      return '压缩位 ' + (parseInt(b[0], 16) ? '1（压缩）' : '0（明文）') + ' · 消息长度 ' + len + ' B · 实际载荷 ' + (b.length - 5) + ' B'
        + (len !== b.length - 5 ? '（长度不一致：可能被截断或跨帧）' : '');
    }
    if (id === 'jsonrpc'){
      need();
      let o;
      try { o = JSON.parse(q); } catch (e) { throw new Error('不是合法 JSON：' + e.message); }
      const ok = (o.jsonrpc === '2.0') && (typeof o.method === 'string' || 'result' in o || 'error' in o);
      return (ok ? '合法 JSON-RPC 2.0' : '结构可疑：需 jsonrpc:"2.0" 与 method/result/error 之一')
        + '\n· method ' + (o.method || '—') + ' · id ' + (o.id === undefined ? '—' : o.id)
        + ' · params ' + (o.params ? (Array.isArray(o.params) ? '数组 ' + o.params.length + ' 项' : '对象') : '—');
    }
    if (id === 'hex'){
      need();
      const hexish = /^[0-9a-fA-F\s]+$/.test(q) && q.replace(/\s/g, '').length % 2 === 0;
      if (hexish){
        const b = toolHexBytes(q);
        return 'Hex → 文本：' + b.map(x => String.fromCharCode(parseInt(x, 16))).join('').replace(/[^\x20-\x7e]/g, '·')
          + '\n规范化 Hex：' + b.join(' ').toUpperCase() + '（' + b.length + ' B）';
      }
      const enc = typeof TextEncoder === 'function' ? Array.from(new TextEncoder().encode(q)) : [];
      return '文本 → Hex：' + enc.map(x => x.toString(16).padStart(2, '0')).join(' ').toUpperCase() + '（' + enc.length + ' B）';
    }
    if (id === 'script'){
      need();
      const pairs = q.split(/[,\s]+/).map(s => s.match(/^(\d+)[:=](.+)$/)).filter(Boolean);
      if (!pairs.length) throw new Error('格式：偏移:字段，如 0:version 1:type 2:length');
      return '// 只读解码草稿（不执行、不联网）\nfunction decode(bytes){\n  const out = {};\n'
        + pairs.map(m => '  out.' + m[2].replace(/[^\w]/g, '_') + ' = bytes.slice(' + m[1] + ');').join('\n')
        + '\n  return out;\n}';
    }
    return '原型示意：正式实现由 Toolbox 模块本地执行（不上传、不联网），结果只读（TLB-1001）';
  } catch (e) {
    return '执行失败：' + e.message;
  }
}
