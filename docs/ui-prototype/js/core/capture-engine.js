/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 抓包核心逻辑（原型内存版，v3.4）：把「实时采集」做成可复现的最小引擎
 * 正式实现对应 CaptureService + AppScopeFilter + CaptureSequencer（§21）：
 *  - 序号单调：新包 seq = 当前最大 seq + 1；迟到包只追加到尾部并打 late 标记，不重排
 *  - 三通道隔离：只往当前通道的 PACKETS（= 当前会话 packs）里写，采集开关各自独立
 *  - 网卡通道按 BPF 预设做入口过滤；应用通道只收所选进程；Web 通道只出代理可见的协议
 * 引擎只负责「采什么、怎么入队、何时停」，渲染仍走 core/render.js 的统一入口。 */
const CAP_ENGINE = {
  baseIntervalMs: 800,        // v3.22：1× 时的出包间隔；倍速 = base / speed
  intervalMs: 800,
  speed: 1,                   // v3.22：演示倍速（0.5 / 1 / 2 / 4），由演示控制条循环切换
  timer: null,
  warned: false,
  seqFloor: 0,
  stats: { nic:{ packets:0, bytes:0, filtered:0 }, app:{ packets:0, bytes:0, filtered:0 }, web:{ packets:0, bytes:0, filtered:0 } }
};

/* 采集模板直接取 data 层的流模板（与种子同源）：新包和历史包看起来是同一批流量
 *  - 网卡：NIC_FLOW_TPL 全量（含 mDNS / DNS / ARP / ICMPv6 等无主流量，owner 天然 unknown）
 *  - 应用：只取属于已勾选应用的流（没有勾选就退化为全部有主流量），归属恒为 exact
 *  - Web：WEB_FLOW_TPL（HTTP/2 · WebSocket · 明文 HTTP/1.1 · CONNECT 隧道） */
function engineTemplates(){
  if (state.captureMode === 'web') return WEB_FLOW_TPL;
  if (state.captureMode === 'app'){
    const picked = NIC_FLOW_TPL.filter(t => t.app && state.selectedApps.indexOf(t.app) >= 0);
    return picked.length ? picked : NIC_FLOW_TPL.filter(t => !!t.app);
  }
  return NIC_FLOW_TPL;
}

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
/* 新包时间接在「已捕获的最后一个包」之后递增：种子固定在 21:04 / 21:10，
 * 若直接用系统时钟会出现「新包时间早于历史包」的倒流，看起来不像同一次采集。
 * ponytail: 只在当前通道数组内接续（跨通道各走各的钟），不做全局时间轴对齐。 */
function engineNextTime(){
  const last = PACKETS.length ? String(PACKETS[PACKETS.length - 1].time || '') : '';
  const m = last.match(/^(\d{2}):(\d{2}):(\d{2})\.(\d{3})$/);
  if (!m) return engineClock();
  const ms = ((+m[1] * 60 + +m[2]) * 60 + +m[3]) * 1000 + (+m[4]) + 12 + Math.floor(Math.random() * 700);
  const p = (n, w) => String(n).padStart(w || 2, '0');
  const s = Math.floor(ms / 1000);
  return p(Math.floor(s / 3600) % 24) + ':' + p(Math.floor(s / 60) % 60) + ':' + p(s % 60) + '.' + p(ms % 1000, 3);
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

/* 造一个包：模板决定 host / 协议栈 / 方法 / 路径，通道决定源地址、URL 形态与归属质量 */
function enginePacket(){
  const mode = state.captureMode;
  const tpl = engineTemplates();
  const t = tpl[Math.floor(Math.random() * tpl.length)];
  const path = t.paths[Math.floor(Math.random() * t.paths.length)];
  const isWeb = mode === 'web';
  const seq = engineNextSeq();
  const late = Math.random() < 0.08;
  const pkt = {
    seq: late ? Math.max(1, seq - 1) : seq,
    time: engineNextTime(),
    app: t.app || null,
    proto: t.proto,
    stack: t.stack,
    src: (isWeb ? '127.0.0.1' : curNic().ipv4) + ':' + (isWeb ? 51440 + Math.floor(Math.random() * 900) : 42000 + Math.floor(Math.random() * 2400)),
    dst: t.host ? t.dst : (isWeb ? 'example.org:443' : t.dst),
    len: 60 + Math.floor(Math.random() * 1400),
    owner: t.owner || (mode === 'app' ? 'exact'
      : mode === 'web' ? ['exact', 'exact', 'high'][Math.floor(Math.random() * 3)]
      : ['exact', 'exact', 'high', 'inferred'][Math.floor(Math.random() * 4)]),
    late: late,
    method: t.method,
    /* 无主机名的流（SSH / QUIC / ARP …）URL 就是地址本身；Web 侧 CONNECT 隧道同理 */
    url: isWeb ? (t.scheme ? t.scheme + '://' + t.host + path : path) : (t.host ? t.host + path : path),
    dir: Math.random() < 0.55 ? 'out' : 'in',
    /* 动态模拟也要有拦截 / 改写样本，否则「拦截改写队列」抓包时永远是空的 */
    status: Math.random() < 0.05 ? 'blocked' : Math.random() < 0.12 ? 'modified' : 'pass'
  };
  if (late) pkt.lateMs = 5 + Math.floor(Math.random() * 30);
  return pkt;
}

/* 一次采集体：返回本次入队条数；采集关闭 / 只读会话时返回 -1（调用方据此决定是否继续）
 * v3.22：force = true 时忽略「已暂停」手动推进一轮（演示控制条「单步一轮」），不改变采集开关 */
function engineStep(force){
  if ((!state.capturing && !force) || readonlySession()) return -1;
  const mode = state.captureMode;
  const sess = curSession();
  /* 历史会话或会话切换后 PACKETS 可能已换指向：始终写当前视图数组 */
  const target = PACKETS === sess.packs ? PACKETS : (PACKETS = sess.packs);
  const stat = CAP_ENGINE.stats[mode] || (CAP_ENGINE.stats[mode] = { packets:0, bytes:0, filtered:0 });

  if (mode === 'app' && !state.selectedApps.length){
    state.capturing = false;
    CHANNELS[mode].capturing = false;
    if (!CAP_ENGINE.warned){
      CAP_ENGINE.warned = true;
      toast('应用通道没有选中任何应用：采集已暂停（回到应用页勾选进程后再开始）', 'warning');
      if (typeof render === 'function' && typeof document !== 'undefined') render();
    }
    return -1;
  }

  let added = 0;
  /* 每轮条数按通道区分：网卡是内核态全量（1–3），应用 / Web 走进程与代理侧（1–2），量级更像真实抓包 */
  const batch = 1 + Math.floor(Math.random() * (mode === 'nic' ? 3 : 2));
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
/* v3.22：演示倍速（0.5× / 1× / 2× / 4× 循环）——只改演示定时器的间隔，不改任何契约与采集语义 */
function engineSetSpeed(s){
  const v = Math.max(0.25, Math.min(8, Number(s) || 1));
  CAP_ENGINE.speed = v;
  CAP_ENGINE.intervalMs = Math.max(50, Math.round(CAP_ENGINE.baseIntervalMs / v));
  if (CAP_ENGINE.timer){
    clearInterval(CAP_ENGINE.timer);
    CAP_ENGINE.timer = null;
    engineStart();
  }
  return v;
}
function engineCycleSpeed(){
  const order = [1, 2, 4, 0.5];
  const i = order.indexOf(CAP_ENGINE.speed);
  return engineSetSpeed(order[(i < 0 ? 0 : i + 1) % order.length]);
}
/* v3.22：重置当前通道当前会话为初始演示数据（演示控制条「重置会话」）——
 * 只恢复本会话种子（SESSION_BASE，panel-data.js 启动快照），其他通道与历史会话不受影响；历史会话只读。 */
function engineResetSession(){
  if (readonlySession()) return { ok:false, reason:'readonly' };
  const s = curSession();
  const base = typeof SESSION_BASE !== 'undefined' ? SESSION_BASE[s.id] : null;
  if (!base) return { ok:false, reason:'no-base' };
  const removed = Math.max(0, s.packs.length - base.packs.length);
  const st = CAP_ENGINE.stats[state.captureMode];
  if (st){ st.packets = 0; st.bytes = 0; st.filtered = 0; }
  s.packs = clonePacks(base.packs);
  s.size = base.size;
  PACKETS = s.packs;
  state.batchSel = [];
  state.menu.open = false;
  state.binv.open = false;
  state.detailId = s.packs.length ? s.packs[0].seq : null;
  state.detailOpen = META[state.platform].desktop && s.packs.length > 0;
  engineReset();                     /* 重新以种子最大序号为下限、清掉无应用告警标记 */
  return { ok:true, count:s.packs.length, removed:removed };
}
/* v3.22：补上缺失的「重新开始」（主工具栏「重开」/ F7 / 配置中心「应用并重新开始」共用）：
 * 清空本通道当前会话的包并继续采集；序号不回收（沿用 CAP_ENGINE.seqFloor 下限）。历史会话只读。 */
function restartCapture(){
  if (readonlySession()){ toast('「' + curSession().name + '」是历史会话（只读）：请先新建会话再重新开始'); return false; }
  const s = curSession();
  s.packs.length = 0;
  s.size = 0;
  PACKETS = s.packs;
  state.batchSel = [];
  state.detailId = null;
  state.detailOpen = false;
  const st = CAP_ENGINE.stats[state.captureMode];
  if (st){ st.packets = 0; st.bytes = 0; st.filtered = 0; }
  state.capturing = true;
  CHANNELS[state.captureMode].capturing = true;
  render();
  toast('已重新开始：清空' + MODE_LABEL[state.captureMode] + '通道当前会话并继续采集（其他通道不受影响）');
  return true;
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
