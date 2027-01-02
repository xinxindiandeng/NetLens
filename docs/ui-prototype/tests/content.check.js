/* 面板内容增强自检（无框架）：node tests/content.check.js
 * 规则（规范 §26.3.2 / 原型 v3.24）：内容件（指标卡 / 双栏 / 清单项）→ 声明式面板补指标与操作 →
 * 弹窗面板 follow / editpkt / replay / mockserver / codegen 用专用内容渲染并真实可操作。
 * 直接加载真实脚本，断言：
 *  1) 通用内容件：kpiRow / dpCols / dpItem 的渲染与转义
 *  2) 声明式面板：每个 PANEL_SPECS 条目都有 kpis 与 acts，specPanel 输出指标行与操作区
 *  3) 全量面板：三通道所有可见面板 renderPanelBody 均返回非空、不出现「未实现 / 不存在」
 *  4) 5 个内容型弹窗：渲染结构 + 真实动作（选流 / 换语言 / 复制 / 重放 / Mock 增删启停 / 字段校验与发送） */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const files = [
  'js/data/packets.js', 'js/data/capture.js', 'js/data/nic-analysis.js', 'js/data/txn-analysis.js',
  'js/data/platforms.js', 'js/core/packet-bytes.js', 'js/core/state.js', 'js/core/ui-kit.js', 'js/core/helpers.js',
  'js/data/panel-data.js', 'js/data/protocols.js', 'js/data/tcp-seq.js', 'js/core/capture-engine.js',
  'js/panels/protocol-panels.js', 'js/panels/panel-renderers.js', 'js/panels/spec-panels.js',
  'js/components/workspace-chrome.js', 'js/components/dialogs.js', 'js/core/actions.js'
];

const asserts = `
function ok(cond, msg){ if (!cond) throw new Error('FAIL: ' + msg); console.log('ok  ' + msg); }
engineStop();                                    /* 文件加载时已 engineStart()（定时器常驻）；自检不需要定时出包 */
var _toasts = [];
function render(){}
function toast(m){ _toasts.push(String(m)); }
var _copied = '';
function copyText(text, okMsg){ _copied = String(text || ''); if (okMsg) _toasts.push(String(okMsg)); }

// ── 1. 通用内容件（v3.24） ──
ok(kpiRow([]) === '' && kpiRow(null) === '', 'kpiRow 空输入返回空串');
const kr = kpiRow([['会话', '4'], ['包', '25', '含重传'], ['名称', '<b>x</b>']]);
ok(kr.indexOf('class="kpi-row"') > 0 && (kr.match(/class="kpi"/g) || []).length === 3, 'kpiRow 渲染 3 个指标卡');
ok(kr.indexOf('<b>4</b><span>会话</span>') > 0, 'kpi：值在前、标签在后（指标卡语义）');
ok(kr.indexOf('<i>含重传</i>') > 0, 'kpi 支持可选副标 <i>');
ok(kr.indexOf('&lt;b&gt;x&lt;/b&gt;') > 0, 'kpi 值按文本转义（不注入 HTML）');
const dc = dpCols('<span>L</span>', '<span>R</span>');
ok(dc.indexOf('class="dp-cols"') > 0 && dc.indexOf('class="dp-col-side"') > 0 && dc.indexOf('class="dp-col-main"') > 0, 'dpCols 输出左清单 + 右主体双栏');
const di = dpItem(true, 'panel', 'follow', '追踪流', '3 包');
ok(di.indexOf('class="dp-item on"') > 0 && di.indexOf('data-act="panel"') > 0 && di.indexOf('data-value="follow"') > 0, 'dpItem 选中态与动作路由属性齐全');
ok(dpItem(false, 'x', 'a"b', 't').indexOf('data-value="a&quot;b"') > 0, 'dpItem data-value 转义引号');
ok(di.indexOf('<b>追踪流</b>') > 0 && di.indexOf('<span>3 包</span>') > 0, 'dpItem 标题与副标分两行');

// ── 2. 声明式面板：每个 spec 面板都有指标与可操作入口 ──
const specIds = Object.keys(PANEL_SPECS);
ok(specIds.length === 27, '声明式面板 27 个（原 32 − 5 个改专用渲染）');
ok(specIds.every(id => Array.isArray(PANEL_SPECS[id].kpis) && PANEL_SPECS[id].kpis.length >= 2), '每个 spec 面板都有 kpis（≥2 个指标）');
ok(specIds.every(id => Array.isArray(PANEL_SPECS[id].acts) && PANEL_SPECS[id].acts.length >= 1), '每个 spec 面板都有 acts（≥1 个操作入口）');
const specConv = specPanel(PANEL_BY_ID['conv']);
ok(specConv.indexOf('class="kpi-row"') > 0 && (specConv.match(/class="kpi"/g) || []).length === 4, 'specPanel 渲染顶部指标卡行（conv 4 个）');
ok(specConv.indexOf('data-act="panel" data-value="follow"') > 0, 'spec 面板操作区可跳转到其它面板（conv → follow）');
const specEmpty = specPanel({ id:'__none__', title:'空面板' });
ok(specEmpty.indexOf('class="kpi-row"') < 0 && specEmpty.indexOf('class="tiny-table"') < 0, '无 spec 的面板不渲染指标行 / 表格（不出现空壳）');

// ── 3. 全量面板：三通道所有可见面板都能渲染出内容 ──
['nic', 'app', 'web'].forEach(ch => {
  loadChannel(ch);
  const ids = channelPanels().map(d => d.id);
  const bad = ids.filter(id => {
    const h = renderPanelBody(id);
    return !h || h.length < 20 || h.indexOf('未实现') >= 0 || h.indexOf('面板不存在') >= 0;
  });
  ok(bad.length === 0, ch + ' 通道 ' + ids.length + ' 个面板全部可渲染（无空壳 / 未实现）' + (bad.length ? '：' + bad.join(',') : ''));
});

// ── 4. 追踪流（follow）：左选流、右看重组内容与指标 ──
loadChannel('nic');
const flows = followFlows();
ok(flows.length > 1 && flows.every(f => f.packets > 1), '默认优先展示多包流（' + flows.length + ' 条）');
const fl0 = panelFollow();
ok(fl0.indexOf('class="dp-cols"') > 0 && fl0.indexOf('data-act="follow-pick"') > 0, '追踪流为双栏：左流列表可点选');
ok((fl0.match(/class="flow-msg (out|in)"/g) || []).length === flows[0].packets, '重组消息条数 = 该流包数（' + flows[0].packets + '）');
ok(fl0.indexOf('class="kpi-row"') > 0 && fl0.indexOf('data-act="follow-copy"') > 0 && fl0.indexOf('data-act="panel" data-value="editpkt"') > 0, '追踪流带流级指标、复制与编辑封包入口');
ok(fl0.indexOf('class="fm-meta"') > 0 && fl0.indexOf('class="fm-body"') > 0, '每条消息分元信息列与载荷列');
if (flows.length > 1){
  _copied = '';
  doPanelAction('follow-pick', { dataset:{ value:flows[1].key } });
  ok(state.followFlow === flows[1].key, 'follow-pick 切换选中流');
  const fl1 = panelFollow();
  ok(fl1.indexOf('class="flow-msg') > 0 && fl1 !== fl0, '切换流后重组内容随流变化');
  _copied = '';
  doPanelAction('follow-copy', { dataset:{} });
  ok(_copied.indexOf('追踪流 ') === 0 && _copied.indexOf('→ #') > 0, 'follow-copy 复制重组文本（含方向与序号）');
}

// ── 5. 代码生成（codegen）：4 种语言 + 来源请求联动 ──
loadChannel('web');
state.codegenLang = 'curl'; state.codegenSeq = null;
const cg = panelCodegen();
ok((cg.match(/data-act="codegen-lang"/g) || []).length === 4, '代码生成 4 个语言页签（seg）');
ok(cg.indexOf('data-act="codegen-pick"') > 0 && cg.indexOf('data-act="codegen-copy"') > 0, '左选来源请求、右复制代码');
ok(cg.indexOf('curl -X ') > 0, '默认生成 curl 命令');
doPanelAction('codegen-lang', { dataset:{ value:'python' } });
ok(state.codegenLang === 'python' && panelCodegen().indexOf('requests.request(') > 0, '切 Python 生成 requests 片段');
doPanelAction('codegen-lang', { dataset:{ value:'js' } });
ok(panelCodegen().indexOf('await fetch(') > 0, '切 JavaScript 生成 fetch');
doPanelAction('codegen-lang', { dataset:{ value:'go' } });
ok(panelCodegen().indexOf('http.NewRequest(') > 0, '切 Go 生成 net/http');
const reqs = codegenReqs();
ok(reqs.length > 0 && reqs.every(p => p.method && p.method !== '—'), '生成来源只含带方法的请求');
if (reqs.length > 1){
  doPanelAction('codegen-pick', { dataset:{ value:String(reqs[1].seq) } });
  ok(state.codegenSeq === reqs[1].seq && panelCodegen().indexOf('#' + reqs[1].seq) > 0, 'codegen-pick 切换来源请求');
}
_copied = '';
doPanelAction('codegen-copy', { dataset:{} });
ok(_copied.indexOf('http.NewRequest(') > 0, 'codegen-copy 复制当前语言代码');
state.codegenLang = 'curl';

// ── 6. 编辑封包（editpkt）：实时校验 + 只有通过才能发送 ──
loadChannel('nic');
EDIT_CFG.ttl = '64'; EDIT_CFG.win = '64240'; EDIT_CFG.payload = 'hello netlens'; EDIT_CFG.status = '';
let ed = panelEditPkt();
ok(ed.indexOf('data-field="edit.ttl"') > 0 && ed.indexOf('data-field="edit.win"') > 0 && ed.indexOf('data-field="edit.payload"') > 0, '字段可改（TTL / Window / Payload 走 data-field）');
ok(ed.indexOf('data-act="edit-send" >校验并发送') > 0 && ed.indexOf('disabled') < 0, '校验通过时「校验并发送」可点');
ok(editChecks().length === 3 && editChecks().every(c => c.ok), '默认值三项校验全部通过');
EDIT_CFG.ttl = '999';
ed = panelEditPkt();
ok(editChecks()[0].ok === false && ed.indexOf('chk-val bad') > 0, 'TTL 越界即时标红');
ok(ed.indexOf('data-act="edit-send" disabled') > 0, '校验失败时发送按钮禁用');
const pktsBefore = PACKETS.length;
doPanelAction('edit-send', { dataset:{} });
ok(PACKETS.length === pktsBefore && EDIT_CFG.status.indexOf('⚠ 校验失败') === 0, '校验失败不发送、只提示原因');
EDIT_CFG.ttl = '64';
doPanelAction('edit-send', { dataset:{} });
ok(PACKETS.length === pktsBefore + 1 && EDIT_CFG.status.indexOf('已发送') === 0, '校验通过后发送 1 条（副本追加尾部）');
ok(PACKETS[PACKETS.length - 1].status === 'sent' && PACKETS[PACKETS.length - 1].source === 'sender', '发送包标记 sent / sender（原包不变）');
PACKETS.pop();
EDIT_CFG.ttl = '999';
doPanelAction('edit-reset', { dataset:{} });
ok(EDIT_CFG.ttl === '64' && EDIT_CFG.status === '', 'edit-reset 恢复默认字段值');

// ── 7. 批量重放（replay）：左选方案、右看参数与包清单、可开始/停止 ──
state.replaySel = 0; state.replayRun = null;
const rp = panelReplay();
ok((rp.match(/data-act="replay-pick"/g) || []).length === REPLAY_SCHEMES.length, '方案列表逐一可点（' + REPLAY_SCHEMES.length + ' 个）');
ok(rp.indexOf('data-act="replay-run"') > 0 && rp.indexOf('data-act="replay-stop"') > 0, '开始 / 停止按钮齐全');
ok(rp.indexOf(esc(REPLAY_SCHEMES[0].pkts[0])) > 0, '右栏列出所选方案的包清单');
doPanelAction('replay-pick', { dataset:{ value:'1' } });
ok(state.replaySel === 1 && panelReplay().indexOf(esc(REPLAY_SCHEMES[1].name)) > 0, 'replay-pick 切换方案');
doPanelAction('replay-run', { dataset:{} });
ok(state.replayRun && state.replayRun.running === true && state.replayRun.total === 100, 'replay-run 进入运行态（压测方案 100 次）');
ok(panelReplay().indexOf('class="bar"') > 0, '运行中显示进度条');
doPanelAction('replay-stop', { dataset:{} });
ok(state.replayRun && state.replayRun.running === false && state.replayRun.status.indexOf('已停止') === 0, 'replay-stop 停止且不回滚已发包');
state.replayRun = { running:false, sent:2, total:5, status:'发送中 2/5 …' };
ok(panelReplay().indexOf('width:40%') > 0, '进度条宽度按 sent/total 计算');
state.replayRun = null; state.replaySel = 0;

// ── 8. Mock 服务器（mockserver）：服务开关 + 规则增删启停 ──
state.captureMode = 'web';
const mk = panelMockServer();
ok(mk.indexOf('data-act="mock-svc"') > 0 && mk.indexOf('data-field="mock.port"') > 0, 'Mock 服务开关与端口可配');
ok((mk.match(/data-act="mock-toggle"/g) || []).length === MOCK_RULES.length && (mk.match(/data-act="mock-del"/g) || []).length === MOCK_RULES.length, '每条规则都有启停与删除');
ok(mk.indexOf('class="kpi-row"') > 0 && (mk.match(/class="kpi"/g) || []).length === 4, 'Mock 顶部 4 个指标（服务 / 规则 / 启用 / 命中）');
const mock0 = MOCK_CFG.on; doPanelAction('mock-svc', { dataset:{} });
ok(MOCK_CFG.on === !mock0, 'mock-svc 切换服务监听状态');
doPanelAction('mock-svc', { dataset:{} });
const m0 = MOCK_RULES[0].on; doPanelAction('mock-toggle', { dataset:{ id:String(MOCK_RULES[0].id) } });
ok(MOCK_RULES[0].on === !m0, 'mock-toggle 切换规则启用');
const n0 = MOCK_RULES.length; doPanelAction('mock-add', { dataset:{} });
ok(MOCK_RULES.length === n0 + 1 && MOCK_RULES[MOCK_RULES.length - 1].on === false, 'mock-add 新增规则默认停用');
doPanelAction('mock-del', { dataset:{ id:String(MOCK_RULES[MOCK_RULES.length - 1].id) } });
ok(MOCK_RULES.length === n0, 'mock-del 删除规则');

// ── 9. 动作与字段接入描述层可抽取的约定 ──
ok(typeof doPanelAction === 'function' && typeof panelFollow === 'function' && typeof panelCodegen === 'function', '内容面板与动作处理器均为全局函数（供 ui-spec 抽取）');

// ── 10. v3.25：其余专用面板补指标条——三通道全部面板都有 2–4 个指标卡 ──
['nic', 'app', 'web'].forEach(ch => {
  loadChannel(ch);
  const bad = channelPanels().filter(d => {
    const h = renderPanelBody(d.id);
    const n = (h.match(/class="kpi"/g) || []).length;
    return h.indexOf('class="kpi-row"') < 0 || n < 2 || n > 4;
  }).map(d => d.id);
  ok(bad.length === 0, ch + ' 通道 ' + channelPanels().length + ' 个面板都有 2–4 个指标卡' + (bad.length ? '：' + bad.join(',') : ''));
});
loadChannel('nic');
const det = panelDetail();
ok(det.indexOf('class="kpi-row"') > 0 && det.indexOf('长度') > 0 && det.indexOf('方向') > 0 && det.indexOf('归属') > 0 && det.indexOf('状态') > 0, '详情面板顶部给出 长度 / 方向 / 归属 / 状态 指标');
ok(panelPacket().indexOf('class="kpi-row"') > 0, '封包面板（五页签）顶部给出 长度 / 方向 / 归属 指标');
ok((panelStats().match(/class="kpi"/g) || []).length === 4 && panelStats().indexOf('峰值桶') > 0 && panelStats().indexOf('平均包长') > 0, '数据流量面板 4 指标（包 / 总字节 / 峰值桶 / 平均包长）');
ok((panelProtocols().match(/class="kpi"/g) || []).length === 4 && panelProtocols().indexOf('应用层') > 0, '协议分层 4 指标（协议 / 包 / 字节 / 应用层）');
ok(panelEndpoints().indexOf('总字节') > 0 && panelEndpoints().indexOf('远端') > 0 && panelEndpoints().indexOf('本机') > 0, '端点统计 4 指标（端点 / 远端 / 本机 / 总字节）');
ok(panelExpert().indexOf('错误') > 0 && panelExpert().indexOf('警告') > 0 && panelExpert().indexOf('提示') > 0, '专家信息 4 指标（条目 / 错误 / 警告 / 提示）');
ok(panelNic().indexOf('快照') > 0 && panelNic().indexOf('在线') > 0 && panelNic().indexOf('当前') > 0, '网卡与过滤器 4 指标（网卡 / 在线 / 当前 / 快照）');
ok((panelIntercept().match(/class="kpi"/g) || []).length === 4 && panelIntercept().indexOf('待决') > 0, '拦截器 4 指标（规则 / 启用 / 停用 / 待决队列）');
loadChannel('app');
ok(['modifier', 'responder', 'redirect'].every(id => (renderPanelBody(id).match(/class="kpi"/g) || []).length === 3), '规则面板（修改器 / 回复器 / 重定向）带 规则 / 启用 / 停用 指标');
ok(panelComposer().indexOf('方案包') > 0 && panelComposer().indexOf('失败') > 0, '发送器 4 指标（方案包 / 循环 / 已发 / 失败）');
ok(panelHttp().indexOf('目标') > 0 && panelHttp().indexOf('间隔') > 0, 'HTTP 发送器 4 指标（方法 / 目标 / 次数 / 间隔）');
ok(panelLog().indexOf('警告') > 0 && panelLog().indexOf('错误') > 0, '日志 4 指标（显示 / 总计 / 警告 / 错误）');
ok(panelToolbox().indexOf('协议工具') > 0 && panelToolbox().indexOf('当前协议') > 0, '工具箱 4 指标（当前协议 / 协议族 / 协议工具 / 当前组）');
ok(panelMcp().indexOf('JSON-RPC') > 0 && panelApi().indexOf('端点') > 0 && panelApi().indexOf('仅回环') > 0, 'AI-MCP / 本地 API 指标条');
ok(panelWebhook().indexOf('接管域') > 0 && panelForwarder().indexOf('丢弃') > 0, 'WebHook / 转发器 指标条');
COMPARE.done = false; COMPARE.rows = []; COMPARE.diff = 0;
ok(panelCompare().indexOf('待比对') > 0 && panelCompare().indexOf('左侧') > 0 && panelCompare().indexOf('右侧') > 0, '封包比对未运行时显示 左侧 / 右侧 字节与待比对');
doPanelAction('compare-run', { dataset:{} });
ok((panelCompare().match(/class="kpi"/g) || []).length === 4 && panelCompare().indexOf('差异') > 0 && panelCompare().indexOf('相同') > 0, '比对完成后指标切换为 差异 / 相同 / 行 / 显示');
COMPARE.done = false; COMPARE.rows = []; COMPARE.diff = 0;

// ── 11. v3.25：取值器（values / webvalues）左清单 + 右主体 ──
loadChannel('app');
state.valueSel = null;
const vals0 = panelValues();
ok(vals0.indexOf('class="dp-cols"') > 0 && (vals0.match(/data-act="value-pick"/g) || []).length === VALUES.length, '取值器为双栏：左清单列出全部取值项（' + VALUES.length + '）');
ok(vals0.indexOf('data-act="value-eval"') > 0 && vals0.indexOf('data-act="value-del"') > 0 && vals0.indexOf('data-act="value-add"') > 0, '右主体提供 重新求值 / 删除 / 添加表达式');
ok(vals0.indexOf('当前结果') > 0 && vals0.indexOf(esc(VALUES[0].result)) > 0, '默认选中清单第一项并在右主体展示当前结果');
const v1 = VALUES[1];
doPanelAction('value-pick', { dataset:{ id:String(v1.id) } });
ok(state.valueSel === v1.id && panelValues().indexOf('dp-item on') > 0 && panelValues().indexOf(esc(v1.name)) > 0, 'value-pick 切换选中项，右主体随之变化');
const exprItem = VALUES.find(v => v.kind === 'expr');
ok(!!exprItem, '演示数据含表达式取值项');
doPanelAction('value-eval', { dataset:{ id:String(exprItem.id) } });
ok(exprItem.result === '256', 'value-eval 重新求值表达式（' + exprItem.result + '）');
const nVal = VALUES.length;
doPanelAction('value-add', { dataset:{} });
ok(VALUES.length === nVal + 1 && state.valueSel === VALUES[VALUES.length - 1].id, 'value-add 新增表达式并选中它');
ok(panelValues().indexOf('新表达式') > 0, '新增后右主体展示新表达式');
const newValId = VALUES[VALUES.length - 1].id;
doPanelAction('value-del', { dataset:{ id:String(newValId) } });
ok(VALUES.length === nVal && state.valueSel === VALUES[0].id, 'value-del 删除后选中项回落清单第一项');
state.valueSel = null;

// ── 12. v3.25：解码器（decoder）左清单 + 右主体测试区 ──
loadChannel('nic');
DEC_TEST.id = 2; DEC_TEST.out = ''; DEC_TEST.input = 'TmV0TGVucyB2My4w'; DEC_TEST.dir = 'decode';
const dec0 = panelDecoder();
ok(dec0.indexOf('class="dp-cols"') > 0 && (dec0.match(/data-act="decoder-pick"/g) || []).length === DECODERS.length, '解码器为双栏：左清单列出全部解码器（' + DECODERS.length + '）');
ok(dec0.indexOf('测试区 · Base64 解包') > 0 && dec0.indexOf('data-field="decTest.input"') > 0 && dec0.indexOf('data-act="decoder-run"') > 0, '右主体展示选中解码器与测试输入区');
doPanelAction('decoder-run', { dataset:{ dir:'decode' } });
ok(DEC_TEST.out === 'NetLens v3.0', 'decoder-run 解码输出写入右主体（' + DEC_TEST.out + '）');
doPanelAction('decoder-pick', { dataset:{ id:'1' } });
ok(DEC_TEST.id === 1 && panelDecoder().indexOf('XOR 解码器') > 0 && panelDecoder().indexOf('单字节异或') > 0, 'decoder-pick 切换解码器，右主体显示其说明与版本');
doPanelAction('decoder-run', { dataset:{ dir:'decode' } });
ok(DEC_TEST.out.length > 0 && DEC_TEST.out.indexOf('失败') < 0 && DEC_TEST.out !== 'NetLens v3.0', '切换后 decoder-run 按新解码器输出');
DEC_TEST.id = 2; DEC_TEST.out = ''; DEC_TEST.dir = 'decode';

console.log('\\n面板内容增强自检通过');
`;

const src = 'var window = { innerWidth:1440, innerHeight:900 };\n'
  + 'var localStorage = (function(){ var s = {}; return { getItem:function(k){ return Object.prototype.hasOwnProperty.call(s,k) ? s[k] : null; }, setItem:function(k,v){ s[k] = String(v); }, removeItem:function(k){ delete s[k]; } }; })();\n'
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n')
  + asserts;
eval(src);   /* eslint-disable-line no-eval */
