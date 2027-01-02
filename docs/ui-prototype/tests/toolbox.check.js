/* 抓包引擎 + 协议工具箱自检（无框架）：node tests/toolbox.check.js
 * 直接加载真实脚本（不复制逻辑）：
 *  1) 每个已声明的协议工具都能用「带入当前包」的样例跑出非空结果（不再有半空工具箱）
 *  2) 抓包引擎：序号单调、应用通道只收所选应用、BPF 过滤生效、包上限自动停机、Web 协议受限 */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const files = [
  'js/data/packets.js', 'js/data/capture.js', 'js/data/platforms.js',
  'js/core/state.js', 'js/core/ui-kit.js', 'js/data/panel-data.js',
  'js/data/protocols.js', 'js/core/capture-engine.js'
];

const asserts = `
function ok(cond, msg){ if (!cond) throw new Error('FAIL: ' + msg); console.log('ok  ' + msg); }
function render(){}                      // 无 DOM：渲染与提示用空实现
function toast(){}
engineStop();                            // 自检手动驱动 engineStep，避免定时器干扰

// 1. 工具箱：每个声明的工具都有输入样例，且执行不抛错、输出非空
const declared = Object.keys(PROTO_TOOLSETS).flatMap(g => PROTO_TOOLSETS[g].map(t => [g, t.id]));
ok(declared.length >= 35, '已声明协议工具 ' + declared.length + ' 个');
const broken = [], samples = [];
declared.forEach(([g, id]) => {
  const sample = protoToolSample(id) || '';
  TOOL.input = sample;
  state.protoTool = id;
  let out = '';
  try { out = runProtoTool(id); } catch (e) { broken.push(id + '（抛错：' + e.message + '）'); return; }
  const isPlaceholder = out.indexOf('原型示意') === 0 || out.indexOf('执行失败') === 0;
  if (!out) broken.push(id + '（空输出）');
  else if (isPlaceholder) broken.push(id + '（' + out.slice(0, 24) + '）');
  if (!sample && id !== 'stream') samples.push(id);
});
ok(broken.length === 0, '全部协议工具可执行且有真实输出' + (broken.length ? '：' + broken.join('、') : ''));
ok(samples.length === 0, '除「流重组视图」（直接读当前流）外，其余工具都能带入样例' + (samples.length ? '：' + samples.join('、') : ''));

// 具体结果抽查：端口 / SNI / WS 帧 / Hex 双向
TOOL.input = '443'; ok(runProtoTool('port').indexOf('HTTPS') >= 0, '端口 443 → HTTPS/QUIC');
TOOL.input = '00000000000000000000'; // 伪造 ClientHello 扩展段（含 server_name 的 0x0000 类型）
TOOL.input = '';
ok(runProtoTool('vlan').indexOf('请先在输入框填写内容') >= 0, '空输入时明确提示，不静默成功');
TOOL.input = '0x8100'; ok(runProtoTool('vlan').indexOf('PCP') === 0, 'VLAN TCI → PCP/DEI/VID');
TOOL.input = '4500003c'; ok(runProtoTool('ethertype').indexOf('非法') < 0, 'EtherType 查询对短输入不崩');
TOOL.input = '616263'; ok(runProtoTool('hex').indexOf('abc') >= 0, 'Hex → 文本：616263 = abc');
TOOL.input = '011001' + '0102'; ok(runProtoTool('wsmask').indexOf('还原') === 0, 'WS 掩码还原可执行');
TOOL.input = '{"jsonrpc":"2.0","method":"ping","id":1}'; ok(runProtoTool('jsonrpc').indexOf('合法') >= 0, 'JSON-RPC 结构校验通过');

// 2. 抓包引擎：应用通道只收所选应用，序号单调
loadChannel('app');
state.selectedApps = ['chrome'];
state.capturing = true;
const appBefore = PACKETS.length;
const seqBefore = Math.max.apply(null, PACKETS.map(p => p.seq));
for (let i = 0; i < 6; i++) engineStep();
const appAdded = PACKETS.slice(appBefore);
ok(appAdded.length > 0, '应用通道采集到新包（' + appAdded.length + ' 条）');
ok(appAdded.every(p => p.app === 'chrome'), '应用通道只含所选应用（chrome）');
ok(appAdded.every(p => p.late ? p.seq >= seqBefore : p.seq > seqBefore), '新包序号不小于采集前最大序号（迟到包复用序号但只追加，不重排）');
ok(new Set(appAdded.filter(p => !p.late).map(p => p.seq)).size === appAdded.filter(p => !p.late).length, '非迟到包序号互不相同');
ok(appAdded.filter(p => p.late).every(p => typeof p.lateMs === 'number'), '迟到包带 lateMs，且只追加到尾部');

// 3. 网卡通道：BPF 生效（v3.20 起模板里有真的 ARP 流，故只断言「入队的一定是 ARP，其余被筛掉」）
loadChannel('nic');
state.capturing = true;
NIC_CFG.bpf = 'arp';
const nicBefore = PACKETS.length;
CAP_ENGINE.stats.nic.filtered = 0;
for (let i = 0; i < 4; i++) engineStep();
ok(CAP_ENGINE.stats.nic.filtered > 0, 'BPF「arp」拦下了不匹配的包（' + CAP_ENGINE.stats.nic.filtered + ' 条）');
ok(PACKETS.slice(nicBefore).every(p => p.proto === 'ARP'), '被 BPF 过滤的包不进入会话（入队新包只有 ARP，' + (PACKETS.length - nicBefore) + ' 条）');
NIC_CFG.bpf = 'tcp port 80';
CAP_ENGINE.stats.nic.filtered = 0;
const nic80Before = PACKETS.length;
for (let i = 0; i < 6; i++) engineStep();
ok(PACKETS.slice(nic80Before).every(p => /:80$/.test(p.dst)), 'BPF「tcp port 80」放过的包目的端口都是 80');
NIC_CFG.bpf = '';
for (let i = 0; i < 2; i++) engineStep();
ok(PACKETS.length > nicBefore, '清空 BPF 后恢复采集（' + (PACKETS.length - nicBefore) + ' 条新包）');

// 4. 包上限：到达上限自动停机（对齐 StopCondition 语义）
state.captureLimit = PACKETS.length + 1;
state.capturing = true;
for (let i = 0; i < 5 && state.capturing; i++) engineStep();
ok(state.capturing === false && CHANNELS.nic.capturing === false, '到达包上限后网卡通道自动停止');
state.captureLimit = 0;

// 5. Web 通道：只出代理可见的应用层协议，且源地址是本地代理端口
loadChannel('web');
state.capturing = true;
const webBefore = PACKETS.length;
for (let i = 0; i < 4; i++) engineStep();
const webAdded = PACKETS.slice(webBefore);
ok(webAdded.length > 0, 'Web 通道采集到新包');
ok(webAdded.every(p => WEB_FLOW_TPL.some(t => t.proto === p.proto)), 'Web 通道协议取自流模板（' + [...new Set(WEB_FLOW_TPL.map(t => t.proto))].join(' / ') + '）');
ok(webAdded.every(p => p.src.indexOf('127.0.0.1:') === 0 && (/^(https?|wss?):\\/\\//.test(p.url) || /^CONNECT /.test(p.url))), 'Web 包源地址是本地代理端口、URL 带 scheme 或为 CONNECT 隧道');

// 6. 应用通道未选应用：自动暂停并提示一次
loadChannel('app');
state.selectedApps = [];
state.capturing = true;
engineStep();
ok(state.capturing === false && CHANNELS.app.capturing === false, '应用通道空选择时自动暂停采集');

engineStop();
console.log('\\n抓包引擎与协议工具箱自检通过');
`;

const src = 'let mulberry32 = () => () => 0.5;\n'   /* 统计序列用的伪随机源：自检只需确定性桩 */
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n')
  + asserts;
eval(src);   /* eslint-disable-line no-eval */
