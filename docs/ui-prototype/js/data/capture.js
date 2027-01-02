/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.26）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 三通道抓包：网卡（Wireshark 式）/ 应用（Fatbeans 式）/ Web（代理 MITM）
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */

/* v3.3：nic = 网卡/接口级（BPF）；app = 按应用定向（PID/归属，§21）；web = 本地代理 MITM（§30）
 * 三者各自持有包集合、采集开关、筛选与会话，切换只换视图，互不影响 */
const CAPTURE_MODES = [['nic', '网卡'], ['app', '应用'], ['web', 'Web']];
const MODE_LABEL = { nic:'网卡', app:'应用', web:'Web' };
/* v3.5：页面 ↔ 通道一一对应（左侧导航即通道）：切页 = loadChannel(该页通道) */
const PAGE_CHANNEL = { workspace:'nic', apps:'app', web:'web' };
function pageOfChannel(mode){
  return Object.keys(PAGE_CHANNEL).find(k => PAGE_CHANNEL[k] === mode) || 'workspace';
}
const MODE_HINT = {
  nic:'网卡级抓包（Wireshark 式）：驱动层 BPF 过滤，看到接口上全部流量',
  app:'按应用定向抓包：只收所选进程/PID 的流量（归属见 §21）',
  web:'HTTP(S) 代理抓包：只收经过本地代理的流量，可解密 HTTPS 明文'
};
/* Web 通道配置（正式实现：ProxyOptions + CertService；与网卡/应用通道互不影响） */
const WEB_CFG = { listen:'127.0.0.1:8888', httpsDecrypt:true, ca:'已安装', scope:'仅浏览器与代理客户端' };

const NICS = [
  { id:'wlan', name:'WLAN', desc:'Intel Wi-Fi 6E AX211', ipv4:'192.168.1.24', ipv6:'fe80::1c2:9dff', mac:'A4:B1:C1:0E:7D:22', up:true, rate:'12.4 MB/s', note:'默认网卡 · 支持监控模式（驱动受限）' },
  { id:'eth',  name:'以太网', desc:'Realtek PCIe 2.5GbE', ipv4:'10.0.0.8', ipv6:'—', mac:'50:EB:F6:11:2A:9C', up:true, rate:'1.2 MB/s', note:'支持混杂模式' },
  { id:'loop', name:'回环', desc:'Loopback Pseudo-Interface 1', ipv4:'127.0.0.1', ipv6:'::1', mac:'—', up:true, rate:'86 KB/s', note:'本机服务调试用（代理/API）' },
  { id:'vpn',  name:'VPN 虚拟网卡', desc:'Wintun / TUN', ipv4:'10.8.0.2', ipv6:'—', mac:'—', up:false, rate:'0 B/s', note:'当前未连接；移动端走 VpnService TUN' }
];

/* 网卡捕获参数（正式实现：CaptureOptions；BPF 编译失败需拒绝启动，NIC-2001） */
const NIC_CFG = {
  adapter:'wlan',
  promisc:true,       // 混杂模式
  snaplen:262144,     // 快照长度（字节）
  buffer:128,         // 内核缓冲（MB）
  immediate:true,     // 立即模式（低延迟）
  /* v3.19：默认预设改为「全部流量」——原型打开就能看到动态流量；
   * 「仅 HTTP / 仅 HTTPS / 仅 DNS …」仍在预设列表里一键切换（引擎按 bpf 过滤并计数） */
  bpfPreset:'all',
  bpf:''
};

const BPF_PRESETS = [
  ['all',    '全部流量',        ''],
  ['http',   '仅 HTTP',         'tcp port 80'],
  ['https',  '仅 HTTPS',        'tcp port 443'],
  ['dns',    '仅 DNS',          'udp port 53'],
  ['tcp',    '全部 TCP',        'tcp'],
  ['udp',    '全部 UDP',        'udp'],
  ['arp',    'ARP',             'arp'],
  ['icmp',   'ICMP / ICMPv6',   'icmp or icmp6'],
  ['noquic', '排除 QUIC',       'not udp port 443'],
  ['subnet', '指定网段',        'net 192.168.1.0/24'],
  ['host',   '指定主机',        'host 192.168.1.1']
];
const BPF_FIELDS = '常用语法：host / net / port / portrange / tcp / udp / icmp / arp / vlan / len；and、or、not 组合；括号分组';

function nicById(id){ return NICS.find(n => n.id === id) || NICS[0]; }
function curNic(){ return nicById(state.nicId || NIC_CFG.adapter); }
/* 会话条/目标条共用的目标摘要：按通道显示接口 / 应用数 / 代理监听（采集中追加实时速率，见 capture-engine.js） */
function captureTargetText(){
  return captureTargetCore() + (typeof engineLiveText === 'function' ? engineLiveText() : '');
}
function captureTargetCore(){
  if (state.captureMode === 'app'){
    const apps = state.selectedApps.map(id => APP_BY_ID[id]).filter(Boolean);
    return '应用 · ' + apps.length + ' 个（' + (apps[0] ? apps[0].name : '—') + (apps.length > 1 ? ' 等' : '') + '）';
  }
  if (state.captureMode === 'web'){
    return 'Web · 代理 ' + WEB_CFG.listen + ' · HTTPS ' + (WEB_CFG.httpsDecrypt ? '解密' : '不解密');
  }
  const picked = selectedNics();
  if (picked.length > 1){
    return '网卡 · ' + picked.map(n => n.name).join(' + ') + '（' + picked.length + ' 张）';
  }
  const n = picked[0] || curNic();
  return '网卡 · ' + n.name + '（' + n.ipv4 + '）';
}
/* v3.10：当前选中的网卡（多选按 nicIds 顺序；空则回退主选 / 默认网卡） */
function selectedNics(){
  const ids = (state.nicIds && state.nicIds.length) ? state.nicIds : [state.nicId || NIC_CFG.adapter];
  return ids.map(nicById).filter((n, i, arr) => arr.indexOf(n) === i);
}
/* 三通道采集状态摘要：当前通道取实时态，其余取各自通道态（证明互不影响） */
function channelStatusText(){
  return CAPTURE_MODES.map(([k, label]) => {
    const on = k === state.captureMode ? state.capturing : CHANNELS[k].capturing;
    return label + (on ? ' 采集中' : ' 已停');
  }).join(' · ');
}
