/* TCP 序列表模拟 + 演示控制条自检（无框架）：node tests/seq.check.js
 * 直接加载真实脚本（不复制逻辑），断言：
 *  1) 流归并（端点对）与序列表的确定性（重复计算一致、追加新包前缀不变）
 *  2) 相对序号 / 确认号不变量、重传 / 乱序 / 补缺口 / 零窗口 / 窗口更新的标记与数值
 *  3) 渲染输出（tcpSeqTable 的壳、当前行高亮、行数上限、非 TCP 空态）
 *  4) 演示控制条对应的引擎行为（暂停单步 / 倍速循环 / 重置快照 / 重新开始 / 只读会话拦截） */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const files = [
  'js/data/packets.js', 'js/data/capture.js', 'js/data/nic-analysis.js', 'js/data/txn-analysis.js',
  'js/data/platforms.js', 'js/core/state.js', 'js/core/ui-kit.js', 'js/core/helpers.js',
  'js/data/panel-data.js', 'js/data/protocols.js', 'js/data/tcp-seq.js', 'js/core/capture-engine.js'
];

const asserts = `
function ok(cond, msg){ if (!cond) throw new Error('FAIL: ' + msg); console.log('ok  ' + msg); }
function render(){}
function toast(){}
engineStop();

// ── 1. 流归并与确定性 ──
const tcpPkts = SEED_PACKETS.filter(tcpSeqCapable);
ok(tcpPkts.length > 20, '种子中 TCP 包 ' + tcpPkts.length + ' 个（' + SEED_PACKETS.length + ' 包中筛出）');
const first = tcpPkts[0];
const info0 = tcpFlowInfo(first);
ok(info0.key.indexOf(' \\u2194 ') > 0 && (info0.dir === 'out' || info0.dir === 'in'), '端点对归并：' + info0.key + '（方向 ' + info0.dir + '）');
/* 详细用例选一条双向流（含服务端回程包），能覆盖 in 方向与相对 Ack 推进 */
const flowKeys = [...new Set(tcpPkts.map(tcpFlowKey))];
const biKey = flowKeys.find(k => {
  const fp = tcpFlowPackets(SEED_PACKETS, k);
  return fp.some(p => tcpFlowInfo(p).dir === 'out') && fp.some(p => tcpFlowInfo(p).dir === 'in');
});
ok(!!biKey, '种子含双向 TCP 流（客户端 → 服务端 + 服务端回程）：' + (biKey || '—'));
const info = tcpFlowInfo(tcpFlowPackets(SEED_PACKETS, biKey)[0]);
const flow = tcpFlowPackets(SEED_PACKETS, biKey);
ok(flow.length > 3 && flow.every(p => tcpFlowKey(p) === info.key), '同一流 ' + flow.length + ' 包共享 key');
ok(flow.every(p => tcpSeqCapable(p)), '流内只含 TCP 能力包（UDP / ARP 不混入）');

const rowsA = tcpSeqRows(flow, info.key);
const rowsB = tcpSeqRows(flow, info.key);
const sig = rs => rs.map(r => [r.index, r.dir, r.relSeq, r.relAck, r.payload, r.win, r.flags, r.markText].join('/')).join(';');
ok(sig(rowsA) === sig(rowsB), '同一流重复计算逐行完全一致（确定性）');
const cut = Math.max(2, Math.floor(flow.length / 2));
const halfSig = sig(tcpSeqRows(flow.slice(0, cut), info.key));
ok(sig(rowsA).indexOf(halfSig) === 0, '只取前 ' + cut + ' 包时，前面行与整条流完全一致（追加新包不改历史行）');

// ── 2. 行不变量 ──
ok(rowsA.length === flow.length && rowsA.every((r, i) => r.index === i + 1), '行数 = 流内 TCP 包数 = ' + rowsA.length + '，序号 1..n');
ok(rowsA.every(r => r.relSeq >= 0 && r.relAck >= 0 && r.payload >= 0), '相对序号 / 相对确认号 / 载荷均非负');
ok(rowsA.every(r => r.flags === (r.payload > 0 ? 'PSH,ACK' : 'ACK')), '标志随载荷：有载荷 PSH,ACK / 无载荷 ACK');
ok(rowsA[0].relAck === 0, '首行相对确认号 = 0（反方向尚未交付）');

/* 相对确认号在各自方向单调不减 */
function ackMonotonic(rows){
  const last = { out:-1, 'in':-1 };
  return rows.every(r => { if (r.relAck < last[r.dir]) return false; last[r.dir] = r.relAck; return true; });
}
ok(ackMonotonic(rowsA), '各方向的相对确认号单调不减');
ok(rowsA.some(r => r.dir === 'out') && rowsA.some(r => r.dir === 'in'), '流内有双向包（out / in）');

/* 全量种子：按流汇总标记覆盖与规则校验 */
const flows = new Map();
SEED_PACKETS.filter(tcpSeqCapable).forEach(p => {
  const k = tcpFlowKey(p);
  if (!flows.has(k)) flows.set(k, tcpFlowPackets(SEED_PACKETS, k));
});
const allRows = [];
let retransBad = 0, oooBad = 0, fillBad = 0, zeroBad = 0, winBad = 0, updBad = 0, winRangeBad = 0;
flows.forEach((fp, k) => {
  const rows = tcpSeqRows(fp, k);
  rows.forEach((r, i) => { r.__k = k; r.__i = i; });
  allRows.push(...rows);
});
allRows.forEach(r => {
  const prior = allRows.filter(o => o.__k === r.__k && o.__i < r.__i && o.dir === r.dir);
  const marks = r.marks.map(m => m.k);
  const has = kk => marks.indexOf(kk) >= 0;
  if (has('retrans')){
    /* 重传：与同方向之前某个正载荷段重叠（复用序号），且不推进 */
    const overlap = prior.some(o => o.payload > 0 && o.relSeq <= r.relSeq && o.relSeq + o.payload >= r.relSeq + r.payload);
    if (!overlap) retransBad++;
  }
  if (has('ooo')){
    const maxEnd = prior.reduce((m, o) => Math.max(m, o.relSeq + o.payload), 0);
    if (r.relSeq - maxEnd < 64) oooBad++;
  }
  if (has('fill')){
    if (!prior.some(o => o.marks.some(m => m.k === 'ooo') && o.relSeq >= r.relSeq)) fillBad++;
  }
  if (has('zero')){
    if (r.win !== 0) zeroBad++;
  } else if (has('winupd')){
    if (r.win !== TCP_SEQ_WIN_UPD) updBad++;
  } else {
    if (!(r.win >= TCP_SEQ_WIN_STD - 8191 && r.win <= TCP_SEQ_WIN_STD)) winRangeBad++;
  }
});
const totMarks = {};
allRows.forEach(r => r.marks.forEach(m => { totMarks[m.k] = (totMarks[m.k] || 0) + 1; }));
ok(allRows.length > 50, '种子全部 TCP 流共 ' + allRows.length + ' 行（' + flows.size + ' 条流）');
ok((totMarks.retrans || 0) > 0 && retransBad === 0, '重传 ' + (totMarks.retrans || 0) + ' 次，均复用之前序号段');
ok((totMarks.ooo || 0) > 0 && oooBad === 0, '乱序 ' + (totMarks.ooo || 0) + ' 次，跳过量 ≥ 64 字节');
ok((totMarks.fill || 0) > 0 && fillBad === 0, '补缺口 ' + (totMarks.fill || 0) + ' 次，均发生在未闭合的乱序缺口之后');
ok((totMarks.zero || 0) > 0 && zeroBad === 0 && winBad === 0, '零窗口 ' + (totMarks.zero || 0) + ' 次，窗口字段 = 0');
ok((totMarks.winupd || 0) > 0 && updBad === 0, '窗口更新 ' + (totMarks.winupd || 0) + ' 次，窗口字段 = ' + TCP_SEQ_WIN_UPD);
ok(winRangeBad === 0, '其余行窗口落在 [' + (TCP_SEQ_WIN_STD - 8191) + ', ' + TCP_SEQ_WIN_STD + ']');
ok((totMarks.late || 0) > 0, '迟到包在序列表带「迟到」标记（' + (totMarks.late || 0) + ' 行）');

/* 零窗口后的下一包（同方向）必定是窗口更新 */
let zeroSeqBad = 0;
allRows.filter(r => r.marks.some(m => m.k === 'zero')).forEach(r => {
  const next = allRows.find(o => o.__k === r.__k && o.dir === r.dir && o.__i === r.__i + 1);
  if (next && !next.marks.some(m => m.k === 'winupd')) zeroSeqBad++;
});
ok(zeroSeqBad === 0, '零窗口行的下一个同方向包必为窗口更新');

/* 汇总计数与行标记一致 */
const sm = tcpSeqSummary(rowsA);
const manual = { total:rowsA.length, retrans:0, ooo:0, fill:0, zero:0, winupd:0, late:0 };
rowsA.forEach(r => r.marks.forEach(m => { if (manual[m.k] != null) manual[m.k]++; }));
ok(sm.total === manual.total && sm.retrans === manual.retrans && sm.ooo === manual.ooo && sm.fill === manual.fill
  && sm.zero === manual.zero && sm.winupd === manual.winupd && sm.late === manual.late
  && sm.normal === rowsA.filter(r => r.marks.length === 0).length, 'summary 统计与行标记逐项一致');

// ── 3. 渲染输出 ──
const curPktSel = flow[flow.length - 1];
const html = tcpSeqTable(curPktSel);
ok(html.indexOf('class="seq-wrap"') >= 0 && html.indexOf('seq-table') >= 0, 'tcpSeqTable 输出序列表壳与表格');
ok(html.indexOf('seq-row on') >= 0, '当前包所在行高亮（.seq-row.on）');
ok(html.indexOf('data-act="select-packet"') >= 0, '行点击走 select-packet 选中包');
ok(html.indexOf('seq-note') > html.indexOf('</table>'), '模拟说明在表格之后（不随滚动区吸顶）');
const rowHtml = html.match(/class="seq-row/g) || [];
ok(rowHtml.length > 0 && rowHtml.length <= 24, '最多渲染 24 行（本流 ' + rowsA.length + ' 行 → 渲染 ' + rowHtml.length + ' 行）');
const v = tcpSeqViewOf(curPktSel);
ok(v && v.rows.length === rowsA.length && v.cur === rowsA.length - 1 && v.summary.total === rowsA.length, 'tcpSeqViewOf 定位当前行（cur=' + v.cur + '）与摘要');
const rowOf = tcpSeqRowOf(curPktSel);
ok(rowOf && rowOf.pkt.seq === curPktSel.seq, 'tcpSeqRowOf 按包序号返回当前包对应的序列表行');
const udp = SEED_PACKETS.find(p => !tcpSeqCapable(p));
ok(!!udp && tcpSeqTable(udp).indexOf('seq-empty') >= 0 && tcpSeqTable(udp).indexOf('不是 TCP') >= 0, '非 TCP 包给出空态说明（' + (udp ? udp.proto : '—') + '）');

// ── 4. 演示控制条对应的引擎行为 ──
loadChannel('nic');
const s0 = curSession();
const baseLen = SESSION_BASE[s0.id].packs.length;
ok(s0.packs.length === baseLen && PACKETS === s0.packs, '种子会话与初始快照一致（' + baseLen + ' 包）');
state.capturing = false;
CHANNELS.nic.capturing = false;
const before = PACKETS.length;
const added = engineStep(true);
ok(added > 0 && PACKETS.length === before + added, '暂停时「单步一轮」仍推进 ' + added + ' 包');
ok(state.capturing === false && CHANNELS.nic.capturing === false, '单步不改变采集开关');
ok(engineStep() === -1, '暂停且非单步：engineStep 不出包');
ok(engineCycleSpeed() === 2 && CAP_ENGINE.intervalMs === 400, '倍速 1× → 2×（间隔 800 → 400 ms）');
ok(engineCycleSpeed() === 4 && CAP_ENGINE.intervalMs === 200, '倍速 2× → 4×（间隔 200 ms）');
ok(engineCycleSpeed() === 0.5 && CAP_ENGINE.intervalMs === 1600, '倍速 4× → 0.5×（间隔 1600 ms）');
ok(engineCycleSpeed() === 1 && CAP_ENGINE.intervalMs === 800, '倍速 0.5× → 1×（间隔 800 ms）');
const rr = engineResetSession();
ok(rr.ok === true && rr.count === baseLen && rr.removed === added && PACKETS.length === baseLen,
  '重置会话恢复初始快照（清除模拟新增 ' + (rr.removed || 0) + ' 包）');
ok(PACKETS[0].seq === SESSION_BASE[s0.id].packs[0].seq && PACKETS !== SESSION_BASE[s0.id].packs, '重置后是快照的克隆（不共享引用）');
const rs = restartCapture();
ok(rs === true && PACKETS.length === 0 && s0.size === 0 && state.capturing === true && CHANNELS.nic.capturing === true,
  '重新开始：清空当前会话并继续采集');

/* 只读（历史）会话：重置 / 单步 / 重新开始都被拦截 */
const closed = SESSIONS.find(s => s.status !== 'active');
ok(!!closed, '历史只读会话存在（' + (closed ? closed.name : '—') + '）');
loadChannel(closed.mode, closed.id);
ok(readonlySession() === true, '切到历史会话后 readonlySession() = true');
const rr2 = engineResetSession();
ok(rr2.ok === false && rr2.reason === 'readonly', '只读会话重置被拒绝（reason=readonly）');
ok(engineStep(true) === -1, '只读会话单步被拒绝');
ok(restartCapture() === false, '只读会话重新开始被拒绝');

console.log('\\nTCP 序列表与演示控制自检通过');
`;

const src = 'let mulberry32 = () => () => 0.5;\n'
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n')
  + asserts;
eval(src);   /* eslint-disable-line no-eval */
