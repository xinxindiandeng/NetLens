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
