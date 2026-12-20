/* 抓包核心逻辑（原型内存版，v3.4）：把「实时采集」做成可复现的最小引擎
 * 正式实现对应 CaptureService + AppScopeFilter + CaptureSequencer（§21）：
 *  - 序号单调：新包 seq = 当前最大 seq + 1；迟到包只追加到尾部并打 late 标记，不重排
 *  - 三通道隔离：只往当前通道的 PACKETS（= 当前会话 packs）里写，采集开关各自独立
 *  - 网卡通道按 BPF 预设做入口过滤；应用通道只收所选进程；Web 通道只出代理可见的协议
 * 引擎只负责「采什么、怎么入队、何时停」，渲染仍走 core/render.js 的统一入口。 */
const CAP_ENGINE = {
  intervalMs: 800,
  timer: null,
  warned: false,
  seqFloor: 0,
  stats: { nic:{ packets:0, bytes:0, filtered:0 }, app:{ packets:0, bytes:0, filtered:0 }, web:{ packets:0, bytes:0, filtered:0 } }
};

/* 采集模板：host / port / 协议 / 栈 / 方法 / 路径（不含通道差异，通道差异在 enginePacket() 里拼） */
const ENGINE_TEMPLATES = [
  { host:'142.250.72.14',  port:443,  proto:'TLS 1.3',  stack:'TCP → TLS 1.3', method:'GET',  path:'/search?q=netlens' },
  { host:'101.91.37.22',   port:443,  proto:'TLS 1.3',  stack:'TCP → TLS 1.3', method:'POST', path:'/v1/sync' },
  { host:'203.119.130.6',  port:443,  proto:'QUIC',     stack:'UDP → QUIC',    method:'—',    path:'/rpc/msg' },
  { host:'224.0.0.251',    port:5353, proto:'mDNS',     stack:'UDP → mDNS',    method:'—',    path:'/lan-discovery' },
  { host:'10.0.2.20',      port:22,   proto:'SSH',      stack:'TCP → SSH',     method:'—',    path:'/session' },
  { host:'52.112.0.18',    port:443,  proto:'TLS 1.2',  stack:'TCP → TLS 1.2', method:'POST', path:'/v2/manifest' },
  /* 默认 BPF 预设是「仅 HTTP」（tcp port 80）：模板里必须有 80 端口流量，否则一打开就“0 包” */
  { host:'93.184.216.34',  port:80,   proto:'HTTP/1.1', stack:'TCP → HTTP/1.1', method:'GET', path:'/index.html' },
  { host:'10.0.2.30',      port:80,   proto:'HTTP/1.1', stack:'TCP → HTTP/1.1', method:'POST', path:'/api/login' }
];
/* Web 通道只会看到代理解出来的应用层协议（网卡看到的是 TLS 壳） */
const ENGINE_WEB_PROTOS = ['HTTP/1.1', 'HTTP/2', 'WebSocket', 'TLS 1.3'];

function engineReset(){
  CAP_ENGINE.seqFloor = PACKETS.reduce((m, p) => Math.max(m, p.seq || 0), 0);
  CAP_ENGINE.warned = false;
}
function engineNextSeq(){
  const top = PACKETS.reduce((m, p) => Math.max(m, p.seq || 0), CAP_ENGINE.seqFloor);
  return top + 1;
}
function engineClock(){
  const d = new Date();
  const p = (n, w) => String(n).padStart(w || 2, '0');
  return p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds()) + '.' + p(d.getMilliseconds(), 3);
}
function engineAppPool(){
  const pool = state.selectedApps.map(id => APP_BY_ID[id]).filter(a => a && a.running);
  /* 网卡 / Web 通道不按应用定向：选了但没运行时也要能出包（否则看起来「抓不到东西」） */
  if (state.captureMode !== 'app' && !pool.length) return APPS.filter(a => a.running).slice(0, 3);
  return pool;
}

/* 极简 BPF 求值：支持 tcp/udp/icmp/arp、port N、host X、net X/前缀、and/or/not 与括号外的顺序组合。
 * ponytail: 不是真正的 BPF 编译器——不认识的词法按“放过”处理，避免原型里静默吞包；正式实现由 NIC-2001 拒绝非法语法。 */
function engineBpfMatch(expr, p){
  const text = String(expr || '').trim().toLowerCase();
  if (!text) return true;
  return text.split(/\s+or\s+/).some(part => {
    let neg = false, s = part.trim();
    if (s.startsWith('not ')){ neg = true; s = s.slice(4).trim(); }
    const ok = s.split(/\s+and\s+/).every(term => engineBpfTerm(term.trim(), p));
    return neg ? !ok : ok;
  });
}
function engineBpfTerm(term, p){
  if (!term) return true;
  const port = Number((String(p.dst).match(/:(\d+)$/) || [])[1] || 0);
  const stack = String(p.stack || ''), proto = String(p.proto || '');
  const words = term.split(/\s+/).filter(Boolean);
  let ok = true;
  for (let i = 0; i < words.length; i++){
    const w = words[i];
    if (w === 'tcp') ok = ok && /TCP/.test(stack);
    else if (w === 'udp') ok = ok && /UDP/.test(stack);
    else if (w === 'arp') ok = ok && proto === 'ARP';
    else if (w === 'icmp' || w === 'icmp6') ok = ok && /ICMP/.test(proto);
    else if (w === 'port') ok = ok && String(port) === words[++i];
    else if (w === 'portrange'){
      const r = String(words[++i] || '').split('-').map(Number);
      ok = ok && port >= r[0] && port <= (r[1] || r[0]);
    }
    else if (w === 'host'){ const v = String(words[++i] || ''); ok = ok && (p.src + ' ' + p.dst).includes(v); }
    else if (w === 'net'){ const v = String(words[++i] || '').split('/')[0]; ok = ok && (p.src + ' ' + p.dst).includes(v); }
    /* 未识别词法放过（原型），正式实现由 BPF 编译器在启动时拒绝（NIC-2001） */
  }
  return ok;
}

/* 造一个包：通道决定源地址、URL 形态、是否可能出现「未归属」 */
function enginePacket(){
  const mode = state.captureMode;
  const t = ENGINE_TEMPLATES[Math.floor(Math.random() * ENGINE_TEMPLATES.length)];
  const pool = engineAppPool();
  const appDef = pool.length ? pool[Math.floor(Math.random() * pool.length)] : null;
  const ephemeral = 49000 + Math.floor(Math.random() * 16000);
  const isWeb = mode === 'web';
  const proto = isWeb ? ENGINE_WEB_PROTOS[Math.floor(Math.random() * ENGINE_WEB_PROTOS.length)] : t.proto;
  const stack = isWeb ? 'TCP → TLS → ' + proto : t.stack;
  const seq = engineNextSeq();
  const late = Math.random() < 0.1;
  const pkt = {
    seq: late ? Math.max(1, seq - 1) : seq,
    time: engineClock(),
    app: appDef ? appDef.id : null,
    proto: proto,
    stack: stack,
    src: (isWeb ? '127.0.0.1' : curNic().ipv4) + ':' + ephemeral,
    dst: t.host + ':' + t.port,
    len: 60 + Math.floor(Math.random() * 1400),
    owner: appDef ? (mode === 'app' ? 'exact' : ['exact', 'high', 'inferred'][Math.floor(Math.random() * 3)]) : 'unknown',
    late: late,
    method: t.method,
    url: (isWeb ? (/HTTP\/1\.1/.test(proto) ? 'http://' : 'https://') + t.host + t.path : t.host + ':' + t.port + t.path),
    dir: Math.random() < 0.5 ? 'out' : 'in',
    status: 'pass'
  };
  if (late) pkt.lateMs = 5 + Math.floor(Math.random() * 30);
  return pkt;
}

/* 一次采集体：返回本次入队条数；采集关闭/只读会话时返回 -1（调用方据此决定是否继续） */
function engineStep(){
  if (!state.capturing || readonlySession()) return -1;
  const mode = state.captureMode;
  const sess = curSession();
  /* 历史会话或会话切换后 PACKETS 可能已换指向：始终写当前视图数组 */
  const target = PACKETS === sess.packs ? PACKETS : (PACKETS = sess.packs);
  const stat = CAP_ENGINE.stats[mode] || (CAP_ENGINE.stats[mode] = { packets:0, bytes:0, filtered:0 });

  if (mode === 'app' && !state.selectedApps.length){
    state.capturing = false;
    CHANNELS[mode].capturing = false;
    if (!CAP_ENGINE.warned){ CAP_ENGINE.warned = true; toast('应用通道没有选中任何应用：采集已暂停（回到应用页勾选进程后再开始）'); }
    return -1;
  }

  let added = 0;
  const batch = 1 + Math.floor(Math.random() * 3);
  for (let i = 0; i < batch; i++){
    const p = enginePacket();
    if (mode === 'nic' && !engineBpfMatch(NIC_CFG.bpf, p)){ stat.filtered++; continue; }
    target.push(p);
    stat.packets++; stat.bytes += p.len; added++;
  }
  if (added){
    sess.size = (sess.size || 0) + target.slice(-added).reduce((s, p) => s + p.len, 0);
    /* 上限（state.captureLimit，0 = 无限制）：到达上限自动停机，语义同正式实现的 StopCondition */
    if (state.captureLimit > 0 && target.length >= state.captureLimit){
      state.capturing = false; CHANNELS[mode].capturing = false;
      toast('已达包上限 ' + state.captureLimit + '：' + MODE_LABEL[mode] + '通道自动停止（其他通道不受影响）');
    }
    /* 用户正在输入/选择时不重绘：整页重渲染会打断打字，也会让正在点的按钮在 mousedown/up 之间被替换 */
    const af = typeof document !== 'undefined' ? document.activeElement : null;
    const busy = af && /^(INPUT|TEXTAREA|SELECT)$/.test(af.tagName);
    if (!busy) render();
  }
  return added;
}

function engineStart(){
  if (CAP_ENGINE.timer) return;
  CAP_ENGINE.timer = setInterval(() => { engineStep(); }, CAP_ENGINE.intervalMs);
}
function engineStop(){
  if (!CAP_ENGINE.timer) return;
  clearInterval(CAP_ENGINE.timer);
  CAP_ENGINE.timer = null;
}
/* 状态栏/目标条用的实时摘要：采集中才有内容 */
function engineLiveText(){
  if (!state.capturing) return '';
  const s = CAP_ENGINE.stats[state.captureMode];
  if (!s) return '';
  return ' · 采集 ' + s.packets + ' 包 / ' + (s.bytes / 1024).toFixed(1) + ' KB' + (s.filtered ? ' · BPF 过滤 ' + s.filtered : '');
}
/* 引擎常驻：是否真正出包由状态判定（采集关闭时 engineStep 直接返回），省掉所有动作点的启停接线 */
engineReset();
engineStart();
