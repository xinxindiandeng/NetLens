/* 三通道隔离自检（无框架）：node tests/channels.check.js
 * 直接加载真实的 data 层脚本（不复制逻辑），断言「切换只换视图、通道状态互不影响」。
 * 只覆盖纯数据函数：loadChannel / saveChannel / SESSIONS / PACKETS 绑定。 */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const files = [
  'js/data/packets.js', 'js/data/capture.js', 'js/data/nic-analysis.js', 'js/data/txn-analysis.js',
  'js/data/platforms.js', 'js/core/state.js', 'js/core/ui-kit.js', 'js/core/helpers.js',
  'js/data/panel-data.js', 'js/panels/spec-panels.js', 'js/core/capture-engine.js'
];

const asserts = `
function ok(cond, msg){ if (!cond) { throw new Error('FAIL: ' + msg); } console.log('ok  ' + msg); }

// 1. 默认落在网卡通道的当前会话，包数组绑定正确
ok(state.captureMode === 'nic', '默认通道 = 网卡');
ok(PACKETS === activeSessionOf('nic').packs, 'PACKETS 指向网卡当前会话的包数组');
ok(PACKETS.length === SEED_PACKETS.length && PACKETS.length >= 200, '网卡会话 ' + PACKETS.length + ' 包（v3.18 扩量后 ≥ 200）');
ok(curSession().mode === 'nic', '当前会话属于网卡通道');

// 2. 切到 Web：数据换成代理包，网卡通道状态不被改写
const nicPackBefore = PACKETS;
loadChannel('web');
ok(state.captureMode === 'web', '切到 Web 通道');
ok(PACKETS !== nicPackBefore, 'Web 通道是另一份包数组（不共享引用）');
ok(PACKETS.every(p => /^(https?|wss?):\\/\\//.test(p.url) || p.url.indexOf('CONNECT ') === 0), 'Web 包 URL 带 scheme 或 CONNECT 隧道');
ok(state.capturing === true, 'Web 通道默认在采集');
ok(CHANNELS.nic.capturing === true && CHANNELS.nic.sessionId === 1, '切走后网卡通道仍在采集、当前会话不变');

// 3. 在 Web 通道停采，只影响 Web；切回网卡仍是采集态
state.capturing = false;
loadChannel('nic');
ok(PACKETS === nicPackBefore && PACKETS.length === nicPackBefore.length, '切回网卡：包数组与包数原样恢复');
ok(state.capturing === true, '网卡通道未被 Web 的停止操作影响');
ok(CHANNELS.web.capturing === false, 'Web 通道记住自己的停止态');

// 4. 应用通道独立：只含所选应用、默认停止
loadChannel('app');
ok(PACKETS === activeSessionOf('app').packs, '应用通道包数组独立');
ok(PACKETS.every(p => ['chrome','wechat','dingtalk','terminal'].indexOf(p.app) >= 0), '应用通道只含目标应用的包');
ok(state.capturing === false, '应用通道默认停止（与网卡/Web 状态不同）');
ok(PACKETS.length === SEED_PACKETS.filter(p => ['chrome','wechat','dingtalk','terminal'].indexOf(p.app) >= 0).length && PACKETS.length >= 40, '应用会话 ' + PACKETS.length + ' 包（四类目标应用的网卡包）');

// 5. 历史会话只读，且不污染通道采集态
loadChannel('web', 5);            // 回到 Web 的活动会话
state.capturing = true;           // 等价于点击「启动」
loadChannel('web', 3);            // 跳到同通道的历史会话
ok(curSession().status === 'closed', '会话 3 是历史会话');
ok(state.capturing === false, '历史会话不允许显示为采集中');
loadChannel('nic');
ok(CHANNELS.web.capturing === true, '只读会话的「已停止」没有回写覆盖 Web 通道状态');
loadChannel('web');
ok(curSession().id === 3, '回到 Web 通道时恢复上次查看的会话');
ok(state.capturing === false, '历史会话视图仍显示已停止（只读）');
loadChannel('web', 5);
ok(state.capturing === true, '切回同通道的活动会话即恢复采集态');

// 6. 每条会话都有合法通道与独立包数组
ok(SESSIONS.every(s => ['nic','app','web'].indexOf(s.mode) >= 0), '会话都带合法通道');
ok(SESSIONS.every(s => Array.isArray(s.packs)), '会话都持有自己的包数组');
ok(new Set(SESSIONS.map(s => s.packs)).size === SESSIONS.length, '会话之间不共享包数组');

// 6.5 v3.18 回归：切通道后 state.filter 来自 CHANNELS[mode].filter（只有 dir/proto/method/status 四个键），
// 缺 app 键时 workPkts 不能把整片列表剔除——否则应用 / Web 页一进去就是 0 条
['nic', 'app', 'web'].forEach(m => {
  loadChannel(m);
  ok(workPkts().length === PACKETS.length && PACKETS.length > 0,
    m + ' 通道默认筛选可见 ' + workPkts().length + ' / ' + PACKETS.length + ' 条（filter 缺 app 键不得整片剔除）');
  state.filter.app = 'chrome';
  ok(workPkts().every(p => p.app === 'chrome'), m + ' 通道按应用筛选：只留 chrome（' + workPkts().length + ' 条）');
  state.filter.app = 'all';
});

// 6.6 v3.19 动态抓包模拟：采集时新包真的入队，字段 / 时间 / 归属正确，停止后不再增长
render = function () {}; toast = function () {};   /* 引擎会触发重绘与提示，自检里换成空实现 */
engineStop();                                      /* 文件加载时已 engineStart()，自检里手动逐步驱动 */
loadChannel('nic');
const nicLen = PACKETS.length;
state.capturing = true;
for (let i = 0; i < 5; i++) engineStep();
const nicAdded = PACKETS.slice(nicLen);
ok(nicAdded.length > 0, '动态模拟：网卡采集 5 轮新增 ' + nicAdded.length + ' 包');
ok(nicAdded.every(p => p.url && p.url.indexOf('undefined') < 0), '新包 URL 完整（无 undefined）');
ok(nicAdded.every(p => /^\\d{2}:\\d{2}:\\d{2}\\.\\d{3}$/.test(p.time)), '新包时间格式与种子一致');
ok(nicAdded.every((p, i) => i === 0 || p.time >= nicAdded[i - 1].time), '新包时间单调不减（接在最后一个包之后，不会倒流）');
ok(nicAdded.every(p => p.seq > 0 && p.len > 0 && !!p.stack && !!p.proto), '新包字段完整（序号 / 长度 / 协议 / 协议栈）');
ok(nicAdded.every(p => !!p.owner), '新包都有归属质量（exact / high / inferred / unknown）');
/* BPF 预设切到「仅 HTTP」：入队的新包必须都是 80 端口，被筛掉的计入 filtered（启动抓包 + 过滤一起验证） */
NIC_CFG.bpfPreset = 'http'; NIC_CFG.bpf = 'tcp port 80';
const filteredBefore = CAP_ENGINE.stats.nic.filtered;
const beforeBpf = PACKETS.length;
for (let i = 0; i < 12; i++) engineStep();
const bpfAdded = PACKETS.slice(beforeBpf);
ok(CAP_ENGINE.stats.nic.filtered > filteredBefore, 'BPF「仅 HTTP」：被筛掉的包计入统计（' + (CAP_ENGINE.stats.nic.filtered - filteredBefore) + ' 个）');
ok(bpfAdded.every(p => /:80$/.test(p.dst)), 'BPF「仅 HTTP」：入队新包目的端口都是 80（' + bpfAdded.length + ' 条）');
NIC_CFG.bpfPreset = 'all'; NIC_CFG.bpf = '';
state.capturing = false;
const stopLen = PACKETS.length;
for (let i = 0; i < 3; i++) engineStep();
ok(PACKETS.length === stopLen, '停止后不再出包（3 轮内 0 新增）');

loadChannel('app');
state.capturing = true;
const appLen = PACKETS.length;
for (let i = 0; i < 4; i++) engineStep();
const appAdded = PACKETS.slice(appLen);
state.capturing = false;
ok(appAdded.length > 0 && appAdded.every(p => state.selectedApps.indexOf(p.app) >= 0),
  '应用通道新包只属于已勾选应用（' + appAdded.map(p => p.app).join(' / ') + '）');

loadChannel('web');
state.capturing = true;
const webLen = PACKETS.length;
for (let i = 0; i < 4; i++) engineStep();
const webAdded = PACKETS.slice(webLen);
state.capturing = false;
ok(webAdded.length > 0 && webAdded.every(p => /^(https?|wss?):\\/\\//.test(p.url) || /^CONNECT /.test(p.url)),
  'Web 通道新包 URL 带 scheme 或为 CONNECT 隧道');
engineStop();

// 7. v3.5 一页一条通道：页面与通道一一对应，切页只换视图不动别的通道
ok(PAGE_CHANNEL.workspace === 'nic' && PAGE_CHANNEL.apps === 'app' && PAGE_CHANNEL.web === 'web', '三个抓包页各绑定一条通道');
ok(pageOfChannel('web') === 'web' && pageOfChannel('app') === 'apps', '通道能反查所属页面');
ok(state.menuGroup === null && state.appPicker === false, '工具二级菜单与应用选择器默认收起');
loadChannel('app');
ok(PACKETS === activeSessionOf('app').packs, '进应用页只换视图指向');
ok(CHANNELS.nic.sessionId === 1 && CHANNELS.web.sessionId === 5, '进应用页不改网卡/Web 的当前会话');

// 8. v3.6 通道面板目录：六分组齐全、条目可用、每个面板都有渲染实现
/* v3.24：panel-renderers.js 的 PANEL_BODY 还接管了 5 个弹窗内容面板（follow / editpkt / replay / mockserver / codegen） */
const LEGACY_BODY = ['detail','packet','protocols','endpoints','expert','intercept','modifier','composer',
  'http','responder','values','redirect','compare','toolbox','log','mcp','api','webhook','forwarder','decoder','nic',
  'follow','editpkt','replay','mockserver','codegen'];
['nic','app','web'].forEach(ch => {
  state.captureMode = ch;
  const list = channelPanels();
  const missing = PANEL_GROUPS.map(([g]) => g).filter(g => !list.some(d => d.group === g));
  ok(missing.length === 0, ch + ' 通道六分组均有面板' + (missing.length ? '（缺 ' + missing.join(',') + '）' : ''));
  ok(list.length >= 18, ch + ' 通道面板数 ≥ 18（实际 ' + list.length + '）');
  ok(list.every(d => d.ch === ch || d.ch === 'all'), ch + ' 通道不会混入其它通道面板');
});
ok(PANEL_DEFS.every(d => LEGACY_BODY.indexOf(d.body || d.id) >= 0 || !!PANEL_SPECS[d.id]), '每个面板都有渲染实现（旧渲染函数或 spec）');
ok(PANEL_DEFS.filter(d => d.body).every(d => PANEL_SPECS[d.id] === undefined), '复用面板不与 spec 重名');

// 9. v3.7 网卡工作台分析层（easytshark 四视图的数据来源）
const nicSeed = SEED_PACKETS;
const flows = nicFlows(nicSeed);
ok(parseEndpoint('10.0.2.15:52341').ip === '10.0.2.15' && parseEndpoint('10.0.2.15:52341').port === '52341', '端点解析：IP 与端口分离');
ok(ipMeta('142.250.72.14').cc === 'US' && ipMeta('10.0.2.15').cc === 'LAN', 'IP 归属地：公网取国家、私有地址取 LAN');
ok(flows.length > 0 && flows.length < nicSeed.length, nicSeed.length + ' 个包聚合成 ' + flows.length + ' 条会话，数量少于包数');
ok(flows.every(f => f.packets >= 1 && f.bytes > 0 && !!f.proto && !!f.duration), '每条会话都有包数 / 字节 / 应用协议 / 持续时长');
ok(nicFilterCats(nicSeed, 'all').length === nicSeed.length, '分类「全部数据包」= 全量');
ok(nicFilterCats(nicSeed, 'tls').length > 0 && nicFilterCats(nicSeed, 'udp').length > 0, '分类：TLS / UDP 都能命中');
ok(nicCatsOf(nicSeed.find(p => p.proto === 'mDNS')).indexOf('dns') >= 0, 'mDNS 归入 DNS 分类');
ok(nicFlowFilter(flows, 'tls').length > 0 && nicFlowFilter(flows, 'tls').length < flows.length, '会话按协议过滤：TLS 子集非空且小于全量');
ok(nicStats('ip', nicSeed).length > 0 && nicStats('protocol', nicSeed).length > 0 && nicStats('country', nicSeed).length > 0, 'IP / 协议 / 国家三种统计都有条目');
ok(nicStats('protocol', nicSeed).reduce((s, r) => s + r.packets, 0) === nicSeed.length, '协议统计的包数合计 = 全量包数');
ok(nicProcesses(nicSeed).length > 0 && nicProcesses(nicSeed).every(r => r.flows > 0), '进程分析：每个进程至少 1 条会话');
ok(urlHost('api.weixin.qq.com/v1/sync') === 'api.weixin.qq.com' && urlHost('10.0.2.20:22') === '', '域名提取：主机名取首段，裸 IP:Port 返回空');

// 10. v3.8 应用 / Web 工作台分析层（FatbeansCreater / Reqable 四视图的数据来源）
const appSeed = APP_SEED, webSeed = WEB_SEED;
ok(pktHost(appSeed[0]) === '10.0.2.20' && pktPath(appSeed[0]) === '/', '应用 URL：裸 IP:Port 取主机，无路径给 /');
ok(pktHost(webSeed[0]) === 'api.weixin.qq.com' && pktPath(webSeed[0]) === '/v1/sync?scene=web', 'Web URL：域名与路径（含查询串）分离');
ok(txnCrypto(webSeed[0]).key === 'dec' && txnCrypto(webSeed[4]).key === 'tunnel' && txnCrypto(webSeed[3]).key === 'clear', '加密状态：HTTPS 已解密 / CONNECT 隧道 / HTTP 明文');
ok(txnFilter('app', appSeed, 'blocked').length === appSeed.filter(p => p.status === 'blocked').length && txnFilter('app', appSeed, 'blocked').length > 0, '应用分类：已拦截请求可筛出（' + txnFilter('app', appSeed, 'blocked').length + ' 条）');
ok(txnFilter('web', webSeed, 'http2').length === webSeed.filter(p => p.proto === 'HTTP/2').length && txnFilter('web', webSeed, 'http2').length > 0, 'Web 分类：HTTP/2 请求可筛出（' + txnFilter('web', webSeed, 'http2').length + ' 条）');
ok(txnGroups('app', appSeed).length === 4, '应用会话：' + appSeed.length + ' 条请求聚成 4 个应用');
ok(txnGroups('web', webSeed).length === new Set(webSeed.map(p => pktHost(p))).size, '域名会话：' + webSeed.length + ' 条请求聚成 ' + txnGroups('web', webSeed).length + ' 个域名');
ok(txnGroups('app', appSeed).every(g => g.reqs > 0 && g.bytes > 0 && g.protos.length > 0 && g.owners), '应用会话字段完整（请求数 / 流量 / 协议 / 归属）');
ok(txnStats('app', appSeed).reduce((s, r) => s + r.reqs, 0) === appSeed.length, '应用统计的请求数合计 = 全量');
ok(txnStats('host', webSeed).length === new Set(webSeed.map(p => pktHost(p))).size && txnStats('status', webSeed).length >= 2, 'Web 统计：域名与处理结果维度都有数据');
ok(txnBlock(appSeed).length === appSeed.filter(p => p.status !== 'pass').length && txnBlock(appSeed).length > 0 && txnBlock(webSeed).length > 0, '拦截改写队列只保留非放行事务');

console.log('\\n三通道隔离自检通过');
`;

const src = 'let mulberry32 = () => () => 0.5;\n'   /* 统计序列用的伪随机源：自检只需确定性桩 */
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n')
  + asserts;
eval(src);   /* eslint-disable-line no-eval */
