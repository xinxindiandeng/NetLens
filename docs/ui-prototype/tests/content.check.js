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

// ── 13. v3.26：面板易用性——清单过滤 / 空状态 / 相关面板 / 放大到弹窗 / HTTP 实时校验 ──
// 13.1 内容件
const emp = dpEmpty('search', '没有匹配', '换个关键词', '<button class="btn" data-act="panel-filter-clear" data-panel="x">清除过滤</button>');
ok(emp.indexOf('class="dp-empty"') > 0 && emp.indexOf('<b>没有匹配</b>') > 0 && emp.indexOf('换个关键词') > 0 && emp.indexOf('data-act="panel-filter-clear"') > 0, 'dpEmpty 输出图标 + 标题 + 原因 + 可选主操作');
ok(dpEmpty('x', '<b>t</b>').indexOf('&lt;b&gt;t&lt;/b&gt;') > 0, 'dpEmpty 标题转义');
state.dpQuery = {};
ok(dpFilterHit('values', '任意文本') === true && dpCountText('values', 3, 6) === '6', '无过滤词时全部命中、计数只显示总数');
const fEl = dpFilter('values', '过滤：名称');
ok(fEl.indexOf('data-role="dp-filter"') > 0 && fEl.indexOf('data-panel="values"') > 0 && fEl.indexOf('data-focus="dpq-values"') > 0, 'dpFilter 输出过滤框（按面板 id、带焦点键）');
state.dpQuery.values = 'BASE';
ok(dpFilterHit('values', 'base64 解包') === true && dpFilterHit('values', '表达式') === false && dpCountText('values', 1, 6) === '1 / 6', '过滤词大小写不敏感、计数显示 匹配 / 总数');
state.dpQuery = {};

// 13.2 取值器 / 解码器 / 追踪流 / 代码生成 / 重放：过滤后清单收敛，无匹配给空状态与清除入口
loadChannel('app');
const valTotal = VALUES.length;
const valExprN = VALUES.filter(v => v.kind === 'expr').length;
state.dpQuery.values = '表达式';
const valF = panelValues();
ok(valF.indexOf('data-role="dp-filter"') > 0 && valF.indexOf('data-panel="values"') > 0, '取值器左清单带过滤框');
ok((valF.match(/data-act="value-pick"/g) || []).length === valExprN && valF.indexOf(valExprN + ' / ' + valTotal) > 0, '按「表达式」过滤只留表达式项（' + valExprN + ' / ' + valTotal + '）');
state.dpQuery.values = 'zzz-no-hit';
const valNone = panelValues();
ok(valNone.indexOf('class="dp-empty"') > 0 && valNone.indexOf('data-act="panel-filter-clear" data-panel="values"') > 0 && valNone.indexOf('data-act="value-pick"') < 0, '过滤无命中显示空状态与「清除过滤」');
doPanelAction('panel-filter-clear', { dataset:{ panel:'values' } });
ok(state.dpQuery.values === '' && (panelValues().match(/data-act="value-pick"/g) || []).length === valTotal, 'panel-filter-clear 清空过滤词并恢复全部清单');
state.valueSel = null;
loadChannel('nic');
state.dpQuery.decoder = 'base64';
const decF = panelDecoder();
ok((decF.match(/data-act="decoder-pick"/g) || []).length === 1 && decF.indexOf('1 / ' + DECODERS.length) > 0 && decF.indexOf('测试区 · Base64 解包') > 0, '解码器过滤只留命中项且右主体保持选中解码器');
state.dpQuery.decoder = 'zzz-no-hit';
ok(panelDecoder().indexOf('class="dp-empty"') > 0 && panelDecoder().indexOf('data-panel="decoder"') > 0, '解码器过滤无命中显示空状态');
state.dpQuery = {};
state.dpQuery.follow = 'zzz-no-hit';
const flNone = panelFollow();
ok(flNone.indexOf('class="dp-empty"') > 0 && flNone.indexOf('data-panel="follow"') > 0, '追踪流过滤无命中显示空状态');
state.dpQuery.follow = followFlows()[0].proto;
ok((panelFollow().match(/data-act="follow-pick"/g) || []).length >= 1, '追踪流按协议过滤可命中');
state.dpQuery = {};
loadChannel('web');
state.dpQuery.codegen = 'zzz-no-hit';
ok(panelCodegen().indexOf('class="dp-empty"') > 0 && panelCodegen().indexOf('data-panel="codegen"') > 0, '代码生成过滤无命中显示空状态');
state.dpQuery.codegen = codegenReqs()[0].method;
ok((panelCodegen().match(/data-act="codegen-pick"/g) || []).length >= 1, '代码生成按方法过滤可命中');
state.dpQuery = {};
state.replaySel = 0; state.replayRun = null;
state.dpQuery.replay = '压测';
const rpF = panelReplay();
ok((rpF.match(/data-act="replay-pick"/g) || []).length === 1 && rpF.indexOf('data-value="1"') > 0 && rpF.indexOf('1 / ' + REPLAY_SCHEMES.length) > 0, '重放方案过滤保留原下标（压测方案 = data-value 1）');
state.dpQuery.replay = 'zzz-no-hit';
ok(panelReplay().indexOf('class="dp-empty"') > 0, '重放方案过滤无命中显示空状态');
state.dpQuery = {};
loadChannel('app');
state.dpQuery.values = 'zzz-no-hit';
const nVal0 = VALUES.length;
doPanelAction('value-add', { dataset:{} });
ok(VALUES.length === nVal0 + 1 && state.dpQuery.values === '' && panelValues().indexOf('新表达式') > 0, 'value-add 清掉过滤词，新增项立即可见');
doPanelAction('value-del', { dataset:{ id:String(VALUES[VALUES.length - 1].id) } });
state.valueSel = null;

// 13.3 空状态：拦截队列 / 发送器方案 / 端点类型 / 专家级别
loadChannel('app');
const q0 = INTERCEPT_QUEUE.map(x => x.done);
INTERCEPT_QUEUE.forEach(x => { x.done = true; });
const icEmpty = panelIntercept();
ok(icEmpty.indexOf('class="dp-empty"') > 0 && icEmpty.indexOf('拦截队列为空') > 0 && icEmpty.indexOf('data-act="queue-pass"') < 0, '拦截队列为空显示空状态（不放行/丢弃按钮）');
INTERCEPT_QUEUE.forEach((x, i) => { x.done = q0[i]; });
const sItems = SENDER.items.slice();
SENDER.items = [];
ok(panelComposer().indexOf('class="dp-empty"') > 0 && panelComposer().indexOf('方案里还没有包') > 0, '发送器方案为空显示空状态');
SENDER.items = sItems;
loadChannel('nic');
state.endpointKind = 'none-kind';
ok(panelEndpoints().indexOf('class="dp-empty"') > 0, '端点统计无该类型显示空状态');
state.endpointKind = 'all';
state.expertLevel = 'none-level';
ok(panelExpert().indexOf('class="dp-empty"') > 0, '专家信息无该级别显示空状态');
state.expertLevel = 'all';

// 13.4 相关面板（PANEL_RELATED）：每个可见面板都有 ≥1 个同通道相关入口，且不自引用
ok(Object.keys(PANEL_RELATED).every(id => PANEL_BY_ID[id]), 'PANEL_RELATED 的键都是有效面板 id');
ok(Object.keys(PANEL_RELATED).every(id => PANEL_RELATED[id].every(x => PANEL_BY_ID[x] && x !== id)), 'PANEL_RELATED 的值都是有效面板且不指向自己');
['nic', 'app', 'web'].forEach(ch => {
  loadChannel(ch);
  const missing = channelPanels().filter(d => renderPanelBody(d.id).indexOf('class="dp-related"') < 0).map(d => d.id);
  ok(missing.length === 0, ch + ' 通道全部面板底部都有「相关面板」行' + (missing.length ? '：' + missing.join(',') : ''));
});
loadChannel('nic');
const relDet = renderPanelBody('detail');
ok(relDet.indexOf('class="dp-related"') > 0 && relDet.indexOf('data-act="panel" data-value="packet"') > 0 && relDet.indexOf('data-value="detail"') < 0, '详情面板相关入口含封包、不含自身');
ok(relDet.indexOf('data-value="compare"') < 0 && relDet.indexOf('data-value="follow"') > 0, '网卡通道不出现应用通道面板（compare），保留同通道 follow');
loadChannel('web');
ok(renderPanelBody('detail').indexOf('data-value="webcompare"') > 0 && renderPanelBody('detail').indexOf('data-value="follow"') < 0, 'Web 通道详情只出现 Web 通道相关面板');
state.platform = 'android';
loadChannel('nic');
const relM = renderPanelBody('detail');
const relMRow = relM.slice(relM.indexOf('class="dp-related"'));
ok(relMRow.indexOf('data-act="mobile-panel" data-value="packet"') > 0 && relMRow.indexOf('data-act="panel"') < 0 && relMRow.indexOf('data-value="follow"') < 0, '移动端相关面板只列 mobile 面板并走 mobile-panel');
state.platform = 'windows';

// 13.5 功能坞「放大到弹窗」+ 弹窗标识区分
loadChannel('nic');
state.dockPanel = 'detail'; state.panelDialog = null; state.dialog = null;
const dockH = renderDock(true);
ok(dockH.indexOf('data-act="panel-expand"') > 0, '功能坞标题栏带「放大到弹窗」按钮');
doPanelAction('panel-expand', { dataset:{} });
ok(state.panelDialog === 'detail' && state.dialog === null, 'panel-expand 把当前功能坞面板以弹窗打开');
const dlgH = renderPanelDialog();
ok(dlgH.indexOf('功能坞面板 · 放大查看') > 0 && dlgH.indexOf('返回原功能坞面板') > 0, '放大打开的弹窗标识为「功能坞面板 · 放大查看」');
doPanelAction('dialog-close', { dataset:{} });
ok(state.panelDialog === null && state.dockPanel === 'detail', '关闭放大弹窗后回到原功能坞面板');
state.dockPanel = 'composer';
doPanelAction('panel-expand', { dataset:{} });
ok(state.panelDialog === 'detail', 'dockPanel 指向复杂面板时放大回落为详情');
state.panelDialog = 'follow';
ok(renderPanelDialog().indexOf('复杂面板 · 弹窗') > 0, '复杂面板弹窗仍标「复杂面板 · 弹窗」');
state.panelDialog = null; state.dockPanel = 'detail';

// 13.6 HTTP 发送器实时校验
loadChannel('app');
const hs = Object.assign({}, HTTP_SENDER);
HTTP_SENDER.url = 'http://api.example.com/v1/echo'; HTTP_SENDER.count = 1; HTTP_SENDER.intervalMs = 0;
const httpOk = panelHttp();
ok(httpOk.indexOf('data-role="http-check"') > 0 && httpOk.indexOf('✓ 校验通过') > 0 && httpOk.indexOf('data-act="http-send" >发送') > 0, '合法输入显示「校验通过」且发送可点');
HTTP_SENDER.url = 'ftp://x';
const httpBad = panelHttp();
ok(httpBad.indexOf('⚠ 仅支持明文 http') > 0 && httpBad.indexOf('data-act="http-send" disabled') > 0, '非法 URL 标红原因并禁用发送');
HTTP_SENDER.url = 'http://api.example.com/v1/echo'; HTTP_SENDER.count = '9999';
const httpCnt = panelHttp();
ok(httpCnt.indexOf('次数非法') > 0 && httpCnt.indexOf('data-act="http-send" disabled') > 0, '次数越界（>1000）标红并禁用发送');
Object.assign(HTTP_SENDER, hs);

console.log('\\n面板内容增强自检通过');
`;

const src = 'var window = { innerWidth:1440, innerHeight:900 };\n'
  + 'var localStorage = (function(){ var s = {}; return { getItem:function(k){ return Object.prototype.hasOwnProperty.call(s,k) ? s[k] : null; }, setItem:function(k,v){ s[k] = String(v); }, removeItem:function(k){ delete s[k]; } }; })();\n'
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n')
  + asserts;
eval(src);   /* eslint-disable-line no-eval */
