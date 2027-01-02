/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 示例应用、封包、指标与页面名
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 3. 演示数据（与 §21 模型一致：应用 / 包 / 归属 / 迟到）
 * ========================================================================= */
const APPS = [
  /* v3.13：补齐系统进程字段（kind 分类 / path 可执行文件 / user 用户 / mem 内存），
   * 供「获取系统进程」对话框展示与选择；id 与原有种子、自检保持兼容 */
  { id:'chrome',    name:'Chrome',              glyph:'C',  color:'#1A73E8', running:true,  group:'running', kind:'app',        instances:'3 个实例', detail:'PID 4820 · 5124 · 6032', pid:4820, path:'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe', user:'Administrator', mem:'412 MB' },
  { id:'wechat',    name:'微信',                glyph:'微', color:'#07C160', running:true,  group:'running', kind:'app',        instances:'1 个实例', detail:'PID 7312', pid:7312, path:'C:\\Program Files\\Tencent\\WeChat\\WeChat.exe', user:'Administrator', mem:'286 MB' },
  { id:'dingtalk',  name:'钉钉',                glyph:'钉', color:'#1E7BFF', running:true,  group:'running', kind:'app',        instances:'1 个实例', detail:'PID 8120', pid:8120, path:'C:\\Program Files\\DingDing\\DingTalk.exe', user:'Administrator', mem:'198 MB' },
  { id:'terminal',  name:'终端',                glyph:'终', color:'#3F4752', running:true,  group:'running', kind:'app',        instances:'1 个实例', detail:'PID 4460', pid:4460, path:'C:\\Windows\\System32\\OpenSSH\\ssh.exe', user:'Administrator', mem:'12 MB' },
  { id:'explorer',  name:'Windows 资源管理器',   glyph:'资', color:'#C27D1A', running:true,  group:'running', kind:'app',        instances:'1 个实例', detail:'PID 3120', pid:3120, path:'C:\\Windows\\explorer.exe', user:'Administrator', mem:'94 MB' },
  { id:'msedge',    name:'Microsoft Edge',      glyph:'E',  color:'#0F7FC4', running:true,  group:'running', kind:'app',        instances:'2 个实例', detail:'PID 5610 · 5728', pid:5610, path:'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', user:'Administrator', mem:'334 MB' },
  { id:'code',      name:'Visual Studio Code',  glyph:'VS', color:'#007ACC', running:true,  group:'running', kind:'app',        instances:'1 个实例', detail:'PID 8840', pid:8840, path:'C:\\Users\\Administrator\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe', user:'Administrator', mem:'512 MB' },
  { id:'powershell',name:'Windows PowerShell',  glyph:'PS', color:'#1E3A8A', running:true,  group:'other',   kind:'app',        instances:'1 个实例', detail:'PID 7210', pid:7210, path:'C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe', user:'Administrator', mem:'48 MB' },
  { id:'feishu',    name:'飞书',                glyph:'飞', color:'#3370FF', running:false, group:'other',   kind:'app',        instances:'未运行', detail:'启动时自动纳入', pid:0, path:'C:\\Users\\Administrator\\AppData\\Local\\Feishu\\Feishu.exe', user:'Administrator', mem:'—' },
  { id:'qq',        name:'QQ',                  glyph:'Q',  color:'#12B7F5', running:false, group:'other',   kind:'app',        instances:'未运行', detail:'启动时自动纳入', pid:0, path:'C:\\Program Files\\Tencent\\QQNT\\QQ.exe', user:'Administrator', mem:'—' },
  { id:'updater',   name:'系统更新',            glyph:'系', color:'#6B7A90', running:false, group:'other',   kind:'background', instances:'后台服务', detail:'PID 1104 · 系统组件', pid:1104, path:'C:\\Windows\\System32\\svchost.exe', user:'SYSTEM', mem:'36 MB' },
  { id:'onedrive',  name:'OneDrive',            glyph:'O',  color:'#0364B8', running:false, group:'other',   kind:'background', instances:'后台进程', detail:'PID 6620', pid:6620, path:'C:\\Users\\Administrator\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe', user:'Administrator', mem:'72 MB' },
  { id:'mail',      name:'邮件',                glyph:'邮', color:'#B45309', running:false, group:'other',   kind:'background', instances:'未运行', detail:'启动时自动纳入', pid:0, path:'C:\\Program Files\\WindowsApps\\Mail\\Mail.exe', user:'Administrator', mem:'—' },
  { id:'music',     name:'音乐',                glyph:'音', color:'#A21CAF', running:false, group:'other',   kind:'background', instances:'未运行', detail:'启动时自动纳入', pid:0, path:'C:\\Program Files\\WindowsApps\\Music\\Music.exe', user:'Administrator', mem:'—' },
  { id:'steam',     name:'Steam',               glyph:'S',  color:'#1B2838', running:false, group:'other',   kind:'background', instances:'未运行', detail:'启动时自动纳入', pid:0, path:'C:\\Program Files (x86)\\Steam\\steam.exe', user:'Administrator', mem:'—' },
  { id:'svchost',   name:'服务主机',            glyph:'服', color:'#64748B', running:true,  group:'other',   kind:'system',     instances:'多实例', detail:'PID 2044 · DcomLaunch', pid:2044, path:'C:\\Windows\\System32\\svchost.exe', user:'SYSTEM', mem:'28 MB' },
  { id:'lsass',     name:'本地安全机构',        glyph:'安', color:'#475569', running:true,  group:'other',   kind:'system',     instances:'1 个实例', detail:'PID 712', pid:712, path:'C:\\Windows\\System32\\lsass.exe', user:'SYSTEM', mem:'22 MB' },
  { id:'dwm',       name:'桌面窗口管理器',      glyph:'窗', color:'#0E7490', running:true,  group:'other',   kind:'system',     instances:'1 个实例', detail:'PID 1560', pid:1560, path:'C:\\Windows\\System32\\dwm.exe', user:'DWM-1', mem:'86 MB' },
  { id:'spoolsv',   name:'打印后台处理',        glyph:'打', color:'#6B7280', running:true,  group:'other',   kind:'system',     instances:'1 个实例', detail:'PID 2880', pid:2880, path:'C:\\Windows\\System32\\spoolsv.exe', user:'SYSTEM', mem:'14 MB' }
];
const APP_BY_ID = {};
APPS.forEach(a => { APP_BY_ID[a.id] = a; });
const UNKNOWN_APP = { id:'unknown', name:'未知', glyph:'?', color:'#8A94A6' };
const OWNER_LABEL = { exact:'Exact', high:'High', inferred:'Inferred', unknown:'Unknown' };

/* v3.13：系统进程分组与过滤（「获取系统进程」对话框与左侧应用列表共用；纯函数，不读 state） */
const PROC_KINDS = [['app','桌面应用'],['background','后台进程'],['system','系统服务']];
const PROC_KIND_NAME = {};
PROC_KINDS.forEach(([k, l]) => { PROC_KIND_NAME[k] = l; });
function procKindOf(a){ return a.kind || (a.running ? 'app' : 'background'); }
function procFilterList(group, q, selected){
  const sel = selected || [];
  const kw = String(q || '').trim().toLowerCase();
  return APPS.filter(a => {
    if (group && group !== 'all'){
      if (group === 'selected'){ if (sel.indexOf(a.id) < 0) return false; }
      else if (procKindOf(a) !== group) return false;
    }
    if (!kw) return true;
    return (a.name + ' ' + a.id + ' ' + (a.pid || '') + ' ' + (a.path || '') + ' ' + (a.detail || '') + ' ' + (a.user || '')).toLowerCase().indexOf(kw) >= 0;
  });
}

/* 包列表：追加顺序 = 采集顺序；1038 为迟到包（追加尾部、不重排）
 * v3.0：补 method / url / dir（out|in|loop）/ status（pass|blocked|modified|sent），供筛选栏与列表列使用
 * v3.3：改名 SEED_PACKETS 作为「网卡通道」种子；视图只读 PACKETS（指向当前会话的包数组） */
const SEED_PACKETS = [
  { seq:1036, time:'21:04:11.902', app:'terminal', proto:'SSH',     stack:'TCP → SSH',     src:'10.0.2.15:51722', dst:'10.0.2.20:22',       len:312,  owner:'exact',    late:false, method:'—',    url:'10.0.2.20:22',                dir:'out',  status:'pass' },
  { seq:1037, time:'21:04:12.015', app:'updater',  proto:'TLS 1.2', stack:'TCP → TLS 1.2', src:'10.0.2.15:44812', dst:'52.112.0.18:443',    len:892,  owner:'inferred', late:false, method:'POST', url:'updates.example.com/v2/manifest', dir:'out', status:'pass' },
  { seq:1039, time:'21:04:12.102', app:'wechat',   proto:'TLS 1.3', stack:'TCP → TLS 1.3', src:'10.0.2.15:49810', dst:'101.91.37.22:443',   len:642,  owner:'high',     late:false, method:'GET',  url:'api.weixin.qq.com/v1/sync',      dir:'out', status:'pass' },
  { seq:1040, time:'21:04:12.180', app:'dingtalk', proto:'TLS 1.3', stack:'TCP → TLS 1.3', src:'10.0.2.15:53422', dst:'203.119.130.6:443',  len:1204, owner:'high',     late:false, method:'POST', url:'api.dingtalk.com/rpc/msg',       dir:'out', status:'modified' },
  { seq:1041, time:'21:04:12.240', app:'dingtalk', proto:'QUIC',    stack:'UDP → QUIC',    src:'10.0.2.15:53422', dst:'203.119.130.6:443',  len:1200, owner:'high',     late:false, method:'—',    url:'203.119.130.6:443',              dir:'in',  status:'pass' },
  { seq:1042, time:'21:04:12.318', app:'chrome',   proto:'TLS 1.3', stack:'TCP → TLS 1.3', src:'10.0.2.15:52344', dst:'142.250.72.14:443',  len:1384, owner:'exact',    late:false, method:'GET',  url:'www.google.com/search?q=netlens', dir:'out', status:'pass' },
  { seq:1043, time:'21:04:12.402', app:'wechat',   proto:'TLS 1.3', stack:'TCP → TLS 1.3', src:'10.0.2.15:49812', dst:'101.91.37.22:443',   len:786,  owner:'high',     late:false, method:'POST', url:'api.weixin.qq.com/v1/upload',    dir:'out', status:'blocked' },
  { seq:1044, time:'21:04:12.515', app:null,       proto:'mDNS',    stack:'UDP → mDNS',    src:'192.168.1.20:5353', dst:'224.0.0.251:5353', len:92,   owner:'unknown',  late:false, method:'—',    url:'224.0.0.251:5353',               dir:'out', status:'pass' },
  { seq:1045, time:'21:04:12.601', app:'chrome',   proto:'TLS 1.3', stack:'TCP → TLS 1.3', src:'10.0.2.15:52350', dst:'142.250.72.30:443',  len:420,  owner:'exact',    late:false, method:'GET',  url:'fonts.gstatic.com/s/roboto.woff2', dir:'out', status:'sent' },
  { seq:1046, time:'21:04:12.703', app:'updater',  proto:'TLS 1.2', stack:'TCP → TLS 1.2', src:'10.0.2.15:44820', dst:'52.112.0.18:443',    len:310,  owner:'inferred', late:false, method:'GET',  url:'updates.example.com/v2/latest',  dir:'out', status:'pass' },
  { seq:1047, time:'21:04:12.811', app:'dingtalk', proto:'TLS 1.2', stack:'TCP → TLS 1.2', src:'10.0.2.15:53422', dst:'203.119.130.6:443',  len:1180, owner:'high',     late:false, method:'POST', url:'api.dingtalk.com/rpc/ack',       dir:'in',  status:'pass' },
  { seq:1038, time:'21:04:12.040', app:'chrome',   proto:'TLS 1.3', stack:'TCP → TLS 1.3', src:'10.0.2.15:52341', dst:'142.250.72.14:443',  len:1206, owner:'exact',    late:true, lateMs:18, method:'GET', url:'www.google.com/gen_204',         dir:'out', status:'pass' }
];

/* v3.3：Web 通道（代理 MITM）种子包。与网卡/应用通道完全独立：
 *  - 源地址是本地代理端口，URL 带 scheme（代理能拿到完整 URL，网卡只能看到 IP:Port）
 *  - 协议列只出现 HTTP/1.1、HTTP/2、WebSocket、TLS（隧道）几类
 *  - 未解密时只剩 CONNECT 隧道元数据（method '—'），解密开关见 WEB_CFG */
const WEB_SEED = [
  { seq:2041, time:'21:10:02.113', app:'chrome',   proto:'HTTP/2',    stack:'TCP → TLS → HTTP/2', src:'127.0.0.1:51422', dst:'api.weixin.qq.com:443',   len:1180, owner:'exact', late:false, method:'GET',  url:'https://api.weixin.qq.com/v1/sync?scene=web', dir:'out', status:'pass' },
  { seq:2042, time:'21:10:02.240', app:'wechat',   proto:'HTTP/2',    stack:'TCP → TLS → HTTP/2', src:'127.0.0.1:51423', dst:'api.weixin.qq.com:443',   len:786,  owner:'exact', late:false, method:'POST', url:'https://api.weixin.qq.com/v1/upload',         dir:'out', status:'blocked' },
  { seq:2043, time:'21:10:02.318', app:'dingtalk', proto:'WebSocket', stack:'TCP → TLS → WS',     src:'127.0.0.1:51430', dst:'stream.dingtalk.com:443', len:412,  owner:'exact', late:false, method:'GET',  url:'wss://stream.dingtalk.com/rpc?upgrade=1',     dir:'out', status:'pass' },
  { seq:2044, time:'21:10:02.402', app:'chrome',   proto:'HTTP/1.1',  stack:'TCP → HTTP/1.1',     src:'127.0.0.1:51431', dst:'neverssl.com:80',         len:640,  owner:'exact', late:false, method:'GET',  url:'http://neverssl.com/',                        dir:'out', status:'pass' },
  { seq:2045, time:'21:10:02.515', app:'chrome',   proto:'TLS 1.3',   stack:'TCP → TLS 1.3',      src:'127.0.0.1:51432', dst:'example.org:443',         len:312,  owner:'exact', late:false, method:'—',    url:'CONNECT example.org:443（未解密）',            dir:'out', status:'pass' },
  { seq:2046, time:'21:10:02.601', app:'wechat',   proto:'HTTP/2',    stack:'TCP → TLS → HTTP/2', src:'127.0.0.1:51423', dst:'api.weixin.qq.com:443',   len:640,  owner:'exact', late:false, method:'GET',  url:'https://api.weixin.qq.com/v1/profile',        dir:'in',  status:'pass' }
];

/* =========================================================================
 * 3.2 v3.18 演示数据扩量（确定性生成，不用随机数：刷新后数据完全一致）
 * 口径与上面的种子包完全一致：序号单调、时间递增、迟到包复用序号且只追加尾部、
 * 归属质量按 Exact / High / Inferred / Unknown 分布、状态含 pass / blocked / modified / sent。
 * 目的：让列表分页、横向滚动、列宽、统计与会话聚合在「几百条」规模下也能被真实检验。
 * ========================================================================= */
const NIC_FLOW_TPL = [
  { app:'chrome',    proto:'TLS 1.3',  stack:'TCP → TLS 1.3',     host:'www.google.com',  dst:'142.250.72.14:443',  method:'GET',  paths:['/search?q=netlens','/gen_204','/complete/search?q=tls','/preferences'] },
  { app:'chrome',    proto:'HTTP/2',   stack:'TCP → TLS → HTTP/2', host:'cdn.jsdelivr.net', dst:'151.101.1.69:443',  method:'GET',  paths:['/npm/marked@12/lib/marked.js','/npm/dayjs@1/dayjs.min.js','/npm/monaco-editor/min/vs/loader.js'] },
  { app:'wechat',    proto:'TLS 1.3',  stack:'TCP → TLS 1.3',     host:'api.weixin.qq.com', dst:'101.91.37.22:443', method:'POST', paths:['/v1/sync','/v1/upload','/v1/profile','/v1/msg/push'] },
  { app:'wechat',    proto:'TLS 1.3',  stack:'TCP → TLS 1.3',     host:'long.weixin.qq.com', dst:'101.91.37.30:443', method:'POST', paths:['/cgi-bin/micromsg-bin/push','/cgi-bin/micromsg-bin/heartbeat'] },
  { app:'dingtalk',  proto:'TLS 1.3',  stack:'TCP → TLS 1.3',     host:'api.dingtalk.com', dst:'203.119.130.6:443',  method:'POST', paths:['/rpc/msg','/rpc/ack','/rpc/contact','/rpc/file/upload'] },
  { app:'dingtalk',  proto:'QUIC',     stack:'UDP → QUIC',        host:'',                dst:'203.119.130.6:443',  method:'—',    paths:['203.119.130.6:443'] },
  { app:'msedge',    proto:'TLS 1.2',  stack:'TCP → TLS 1.2',     host:'edge.microsoft.com', dst:'13.107.42.14:443', method:'GET',  paths:['/config/v1/edge','/update/v1/manifest','/config/v1/experiments'] },
  { app:'code',      proto:'TLS 1.3',  stack:'TCP → TLS 1.3',     host:'marketplace.visualstudio.com', dst:'13.107.6.175:443', method:'POST', paths:['/_apis/extensionquery','/_apis/gallery/publishers','/_apis/gallery/extensions'] },
  { app:'terminal',  proto:'SSH',      stack:'TCP → SSH',         host:'',                dst:'10.0.2.20:22',       method:'—',    paths:['10.0.2.20:22'] },
  { app:'updater',   proto:'TLS 1.2',  stack:'TCP → TLS 1.2',     host:'updates.example.com', dst:'52.112.0.18:443', method:'GET',  paths:['/v2/manifest','/v2/latest','/v2/delta/patches'] },
  { app:'onedrive',  proto:'TLS 1.3',  stack:'TCP → TLS 1.3',     host:'storage.live.com', dst:'13.107.140.6:443',  method:'PUT',  paths:['/upload/chunk','/sync/changes'] },
  { app:null,        proto:'mDNS',     stack:'UDP → mDNS',        host:'',                dst:'224.0.0.251:5353',   method:'—',    paths:['224.0.0.251:5353'],           owner:'unknown' },
  { app:null,        proto:'DNS',      stack:'UDP → DNS',         host:'',                dst:'192.168.1.1:53',     method:'—',    paths:['192.168.1.1:53'],             owner:'unknown' },
  { app:null,        proto:'ARP',      stack:'链路 → ARP',         host:'',                dst:'192.168.1.1:0',      method:'—',    paths:['gateway 192.168.1.1'],         owner:'unknown' },
  { app:null,        proto:'ICMPv6',   stack:'ICMPv6 → NDP',      host:'',                dst:'ff02::1:ff00:1',     method:'—',    paths:['ff02::1:ff00:1'],              owner:'unknown' },
  /* v3.19：默认 BPF 预设是「仅 HTTP」（tcp port 80），模板里必须留明文 HTTP 流量，
   * 否则网卡通道一点「启动」就被自己的过滤器筛成 0 包（真实网卡上明文 HTTP 也确实常见） */
  { app:'chrome',    proto:'HTTP/1.1', stack:'TCP → HTTP/1.1',     host:'neverssl.com',    dst:'93.184.216.34:80',   method:'GET',  paths:['/','/index.html','/favicon.ico'] },
  { app:'updater',   proto:'HTTP/1.1', stack:'TCP → HTTP/1.1',     host:'updates.example.com', dst:'52.112.0.18:80', method:'GET',  paths:['/v2/latest','/v2/manifest'] }
];
/* 时间戳：全部落在 21:04:SS.mmm（秒数由序号推出来，保证单调递增） */
function demoNicTime(sec){
  const s = Math.floor(sec), ms = Math.round((sec - s) * 1000);
  return '21:04:' + (s < 10 ? '0' : '') + s + '.' + (ms < 10 ? '00' + ms : ms < 100 ? '0' + ms : '' + ms);
}
function genNicSeed(count){
  const out = [];
  for (let i = 0; i < count; i++){
    const t = NIC_FLOW_TPL[i % NIC_FLOW_TPL.length];
    const path = t.paths[i % t.paths.length];
    out.push({
      seq: 1048 + i,
      time: demoNicTime(13.02 + i * (0.011 + ((i * 13) % 97) / 8000)),
      app: t.app,
      proto: t.proto,
      stack: t.stack,
      src: '10.0.2.15:' + (42000 + (i * 17) % 2000),
      dst: t.dst,
      len: 180 + (i * 137) % 1400,
      owner: t.owner || (i % 10 < 6 ? 'exact' : i % 10 < 9 ? 'high' : 'inferred'),
      late: false,
      method: t.method,
      url: t.host ? t.host + path : path,
      dir: i % 5 === 3 ? 'in' : 'out',
      status: i % 17 === 0 ? 'blocked' : i % 17 === 5 ? 'modified' : i % 17 === 11 ? 'sent' : 'pass'
    });
  }
  /* 迟到包：复用较早序号、只追加到尾部（与种子里 1038 late 同一口径），用来验证「保序提交」 */
  [3, 41, 118].forEach((k, n) => {
    const base = out[k];
    out.push(Object.assign({}, base, { time: demoNicTime(24.31 + n * 0.42), late: true, lateMs: 12 + n * 9 }));
  });
  return out;
}
SEED_PACKETS.push.apply(SEED_PACKETS, genNicSeed(188));

/* v3.22：服务端回程包（source = 远端服务，direction = 入站）——TCP 序列表要能演示「相对 Ack 随反方向推进」
 * 与入站方向的乱序 / 重传 / 零窗口，种子必须同时含客户端 → 服务端与服务端 → 客户端两侧数据。
 * 只给 3 条已存在的流各补 4 个回程包（SSH / 明文 HTTP / TLS），不改动原有 203 包的序号与统计口径。 */
function genNicReplies(){
  const base = [
    { app:'terminal', proto:'SSH',      stack:'TCP → SSH',      src:'10.0.2.20:22',         dst:'10.0.2.15:51722', url:'10.0.2.20:22' },
    { app:'chrome',   proto:'HTTP/1.1', stack:'TCP → HTTP/1.1', src:'93.184.216.34:80',     dst:'10.0.2.15:42618', url:'neverssl.com/' },
    { app:'chrome',   proto:'TLS 1.3',  stack:'TCP → TLS 1.3',  src:'142.250.72.14:443',    dst:'10.0.2.15:52344', url:'www.google.com/search?q=netlens' }
  ];
  const lens = [54, 890, 1400, 298];   /* 54 = 纯 ACK（无载荷，用来演示 ACK 行与窗口更新） */
  const out = [];
  base.forEach((b, bi) => {
    lens.forEach((len, li) => {
      out.push({
        seq: 1240 + bi * 4 + li,
        time: demoNicTime(26.04 + bi * 0.41 + li * 0.037),
        app: b.app, proto: b.proto, stack: b.stack,
        src: b.src, dst: b.dst,
        len: len,
        owner: 'exact', late: false, method: '—', url: b.url,
        dir: 'in', status: 'pass'
      });
    });
  });
  return out;
}
SEED_PACKETS.push.apply(SEED_PACKETS, genNicReplies());

const WEB_FLOW_TPL = [
  { app:'chrome',   proto:'HTTP/2',    stack:'TCP → TLS → HTTP/2', host:'api.weixin.qq.com',         scheme:'https', method:'GET',  paths:['/v1/sync?scene=web','/v1/profile','/v1/feed','/v1/settings'] },
  { app:'wechat',   proto:'HTTP/2',    stack:'TCP → TLS → HTTP/2', host:'api.weixin.qq.com',         scheme:'https', method:'POST', paths:['/v1/upload','/v1/msg/send','/v1/report'] },
  { app:'dingtalk', proto:'WebSocket', stack:'TCP → TLS → WS',     host:'stream.dingtalk.com',       scheme:'wss',   method:'GET',  paths:['/rpc?upgrade=1','/rpc?upgrade=1&seq=2'] },
  { app:'chrome',   proto:'HTTP/1.1',  stack:'TCP → HTTP/1.1',     host:'neverssl.com',              scheme:'http',  method:'GET',  paths:['/','/index.html'] },
  { app:'msedge',   proto:'HTTP/1.1',  stack:'TCP → HTTP/1.1',     host:'edge.microsoft.com',        scheme:'http',  method:'GET',  paths:['/config/v1/edge','/favicon.ico'] },
  { app:'code',     proto:'HTTP/2',    stack:'TCP → TLS → HTTP/2', host:'marketplace.visualstudio.com', scheme:'https', method:'POST', paths:['/_apis/extensionquery','/_apis/gallery/extensions'] },
  { app:'chrome',   proto:'TLS 1.3',   stack:'TCP → TLS 1.3',      host:'',                          scheme:'',      method:'—',    paths:['CONNECT example.org:443（未解密）','CONNECT github.com:443（未解密）'] }
];
function genWebSeed(count){
  const out = [];
  let seed = 2051;
  for (let i = 0; i < count; i++){
    const t = WEB_FLOW_TPL[i % WEB_FLOW_TPL.length];
    const path = t.paths[i % t.paths.length];
    const url = t.scheme ? t.scheme + '://' + t.host + path : path;
    out.push({
      seq: seed++,   /* v3.18：会话 3 复用前 4 条历史事务，所以这里沿用递增序号 */
      time: '21:10:03.' + (100 + (i * 37) % 800),
      app: t.app,
      proto: t.proto,
      stack: t.stack,
      src: '127.0.0.1:' + (51440 + (i * 13) % 900),
      dst: t.host ? t.host + ':443' : 'example.org:443',
      len: 240 + (i * 211) % 1600,
      owner: 'exact',
      late: false,
      method: t.method,
      url: url,
      dir: i % 4 === 3 ? 'in' : 'out',
      status: i % 13 === 0 ? 'blocked' : i % 13 === 7 ? 'modified' : 'pass'
    });
  }
  return out;
}
WEB_SEED.push.apply(WEB_SEED, genWebSeed(42));

/* 通道/会话切换只换「指向」，包本身不搬家；克隆用于重新开始与新建会话，避免共享引用 */
function clonePacket(p){ return Object.assign({}, p); }
function clonePacks(list){ return list.map(clonePacket); }

/* 当前视图绑定的包数组：由 loadChannel()（panel-data.js）按当前会话重新赋值。
 * 列表 / 筛选 / 详情 / 查看器全部只读它，所以通道隔离不需要改任何渲染代码。 */
let PACKETS = SEED_PACKETS;

/* 指标（与 §21.9 预算一致） */
const METRICS = [
  { k:'未归属率',        v:'2.1%',  s:'阈值 ≤ 3% · 达标',            good:true },
  { k:'Exact + High',   v:'97%',   s:'Exact 86% · High 11%',         good:true },
  { k:'迟到率',          v:'0.04%', s:'阈值 ≤ 0.1% · 水位 20 ms',      good:true },
  { k:'捕获缺口',        v:'0',    s:'capture_gaps 无缺口',           good:true },
  { k:'归属快路径',      v:'240 ns',s:'预算 ≤ 300 ns/包',             good:true },
  { k:'归属 CPU 开销',   v:'3.8%',  s:'预算 ≤ 5% @ 300k pps',         good:true }
];
const PAGE_NAME = { workspace:'抓包工作台（网卡）', apps:'应用抓包', web:'Web 抓包', diag:'归属诊断', wechat:'微信与小程序', tools:'工具（移动端子集）' };

/* =========================================================================
 * 3.1 v2.9 演示数据：上下文菜单模型 + 包字节（二进制/文本双视图）
 *  - 所有字节由确定性伪随机 + 协议头拼出，不依赖外部资源；仅用于原型评审
 *  - 字节坐标统一：ByteSelection(Offset, Length)，Hex 列与文本列共用
 * ========================================================================= */
