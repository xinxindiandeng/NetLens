#!/usr/bin/env node
// NetLens 文档校验（v3.9 审计第 8 步；v3.14 起受检文档 9 份；v3.15 起增 3 项一致性检查）
// 用法：node tools/doc-lint.js
// 校验：表格列数/断表 · F 编号连续性 · § 引用有效性（跨文档合并）· 事件码登记与已用码数 · 版本记录升序 · 行尾统一
//       跨文档重复章节号（白名单放行）· 服务 / 用例跨文档唯一性与索引一致 · 事件码「已用码数」与码段展开一致
//       · 文档声明存在性（§5 未标「规划」的服务类、§2.1 标「已落地」的模块工程必须在 src 中存在）
//       · F 编号引用存在性 · 文档地图版本一致性（v3.116 增；只校验头部声明了版本号的文档）
const fs = require('fs');
const path = require('path');

const ROOT = path.resolve(__dirname, '..');
const DOCS = [
  'docs/架构设计-v2-内核模块服务应用UI.md',
  'docs/功能归属总表.md',
  'docs/事件码总表.md',
  'docs/UI设计与交互规范-v3.8.md',
  'docs/编程与架构规范.md',
  'docs/架构审计报告-v3.9.md',
  'docs/微信与小程序抓包解包解码.md',
  'docs/依赖选型预研与依据.md',
  'docs/JIT-AOT选型预研.md'
];
// 仅参与 § 标题索引（无；v3.14 起旧单体方案已归档到 docs/archive/，不参与校验与索引）
const REF_DOCS = [];
// 非事件码前缀（架构决策记录编号等）
const SKIP_PREFIXES = new Set(['ADR']);

const MAIN = 'docs/架构设计-v2-内核模块服务应用UI.md';
const UI = 'docs/UI设计与交互规范-v3.8.md';
const FUNC = 'docs/功能归属总表.md';
const CODE = 'docs/事件码总表.md';
const WX = 'docs/微信与小程序抓包解包解码.md';

let errors = 0;
const fail = (file, msg) => { console.log(`✗ ${file}: ${msg}`); errors++; };

const cache = new Map();
const read = f => {
  if (!cache.has(f)) cache.set(f, fs.readFileSync(path.join(ROOT, f), 'utf8'));
  return cache.get(f);
};
const linesOf = f => read(f).replace(/\r\n/g, '\n').split('\n');
const cols = l => l.trim().replace(/^\|/, '').replace(/\|$/, '').split(/(?<!\\)\|/).length;

// 表格扫描（第 1、7 节共用）：返回带分隔行的真表格 [{ line, header[], rows[{line, cells[]}] }]
const tablesOf = f => {
  const L = linesOf(f), out = [];
  for (let i = 0; i < L.length; i++) {
    if (!/^\s*\|/.test(L[i])) continue;
    let j = i; while (j < L.length && /^\s*\|/.test(L[j])) j++;
    const b = L.slice(i, j);
    if (b.length >= 2 && /^\s*\|[\s:|-]+\|\s*$/.test(b[1])) {
      const cells = l => l.trim().replace(/^\|/, '').replace(/\|$/, '').split(/(?<!\\)\|/).map(s => s.trim());
      out.push({
        line: i + 1,
        header: cells(b[0]),
        rows: b.slice(2).map((l, k) => ({ line: i + 3 + k, cells: cells(l) }))
      });
    }
    i = j - 1;
  }
  return out;
};
// 章节区间（1-based 行号，[from, to)）：from 为起始标题行，to 为下一个终止标题行
const sectionOf = (f, startRe, endRe) => {
  const L = linesOf(f);
  let a = -1;
  for (let i = 0; i < L.length; i++) {
    if (a < 0) { if (startRe.test(L[i])) a = i; }
    else if (endRe.test(L[i])) return { from: a + 1, to: i + 1 };
  }
  return { from: a < 0 ? 0 : a + 1, to: a < 0 ? 0 : L.length + 1 };
};
const inSec = (t, sec) => t.line > sec.from && t.line < sec.to;

// ---------- 1. 行尾与表格 ----------
for (const f of DOCS) {
  const raw = read(f);
  const loneLF = (raw.match(/[^\r]\n/g) || []).length;
  if (loneLF) fail(f, `存在 ${loneLF} 处非 CRLF 行尾`);

  const L = linesOf(f);
  for (let i = 0; i < L.length; i++) {
    if (!/^\s*\|/.test(L[i])) continue;
    let j = i; while (j < L.length && /^\s*\|/.test(L[j])) j++;
    const b = L.slice(i, j);
    const isTable = b.length >= 2 && /^\s*\|[\s:|-]+\|\s*$/.test(b[1]);
    if (!isTable) {
      // §18 共享内存环的布局示意（非表格），白名单
      if (!/NLRING1|seq\|off\|len/.test(b[0])) fail(f, `L${i + 1} 可疑表格（无分隔行）`);
    } else {
      const w = cols(b[0]);
      b.forEach((l, k) => { if (cols(l) !== w) fail(f, `L${i + k + 1} 列数 ${cols(l)} ≠ 表头 ${w}`); });
    }
    i = j - 1;
  }
}

// ---------- 2. F 编号连续性 ----------
const fNums = [...new Set([...read(FUNC).matchAll(/^\| F(\d{2,3}) \|/gm)].map(m => +m[1]))].sort((a, b) => a - b);
if (!fNums.length) fail(FUNC, '未找到功能编号行');
else {
  const max = fNums[fNums.length - 1];
  const missing = [];
  for (let i = 1; i <= max; i++) if (!fNums.includes(i)) missing.push('F' + i);
  if (missing.length) fail(FUNC, `功能编号缺号 ${missing.length} 个：${missing.slice(0, 20).join(',')}`);
  if (/^\| F\d{2,3} \|/m.test(read(MAIN))) fail(MAIN, '功能表应已迁出，主文档不应再有 F 编号行');
  console.log(`· 功能编号 ${fNums.length} 项（F01–F${max}），无缺号`);
}

// ---------- 3. § 引用有效性（跨全部文档合并，含粗体伪标题） ----------
const headings = new Set();
for (const f of [...DOCS, ...REF_DOCS]) {
  if (!fs.existsSync(path.join(ROOT, f))) continue;
  for (const l of linesOf(f)) {
    const h = l.match(/^#{2,4} (\d+(?:\.\d+)*)[. ]/);
    if (h) headings.add(h[1]);
    const b = l.match(/^\*\*(\d+(?:\.\d+){1,3})[ 　]/); // **18.4.4 领域契约…**
    if (b) headings.add(b[1]);
    const h2 = l.match(/^#{1,4} (\d+(?:\.\d+)*)[. ]/); // # 11. 事件码…（新文档父标题）
    if (h2) headings.add(h2[1]);
  }
}
const refRe = /§(\d+(?:\.\d+){0,2})/g;
let refCount = 0;
for (const f of DOCS) {
  const raw = read(f);
  for (const m of raw.matchAll(refRe)) {
    refCount++;
    const r = m[1];
    if (headings.has(r) || [...headings].some(h => h.startsWith(r + '.'))) continue;
    fail(f, `§${r} 无对应标题（跨文档合并后仍缺失）`);
  }
}
console.log(`· § 引用 ${refCount} 处，标题索引 ${headings.size} 个`);

// ---------- 4. 事件码登记 + 已用码数一致性（v3.15 增强） ----------
const reg = {};
let codeTotal = 0, codeRows = 0;
for (const l of linesOf(CODE)) {
  const m = l.match(/^\| `([A-Z]{2,3})` \|.*?\| ([0-9,\u2013\- ]+) \| (\d+) \|/);
  if (!m) continue;
  codeRows++;
  const set = new Set();
  const seen = new Set();
  for (const rawTok of m[2].split(',')) {
    const tok = rawTok.trim();
    if (!tok) continue;
    const r = tok.match(/^(\d+)[–-](\d+)$/);
    if (r) {
      const a = +r[1], b = +r[2];
      if (b < a) fail(CODE, `事件码 ${m[1]} 码段倒序：${tok}`);
      for (let k = a; k <= b; k++) {
        if (seen.has(k)) fail(CODE, `事件码 ${m[1]}-${k} 重复列出`);
        seen.add(k); set.add(k);
      }
    } else if (/^\d+$/.test(tok)) {
      const k = +tok;
      if (seen.has(k)) fail(CODE, `事件码 ${m[1]}-${k} 重复列出`);
      seen.add(k); set.add(k);
    } else {
      fail(CODE, `事件码 ${m[1]} 无法解析的码段：${tok}`);
    }
  }
  for (const k of set) {
    if (!(k >= 1001 && k <= 4999) || k % 1000 === 0) fail(CODE, `事件码 ${m[1]}-${k} 不在 1001–4999 且类别位 1–4`);
  }
  const declared = +m[3];
  if (declared !== set.size) fail(CODE, `事件码 ${m[1]}「已用码数」${declared} ≠ 码段展开 ${set.size}`);
  codeTotal += set.size;
  reg[m[1]] = set;
}
const prefixes = Object.keys(reg).length;
const bad = new Map();
for (const f of DOCS) {
  for (const m of read(f).matchAll(/\b([A-Z]{2,3})-(\d{4})\b/g)) {
    const [, pre, num] = m;
    if (SKIP_PREFIXES.has(pre)) continue;
    if (!reg[pre]) { bad.set(pre + '-*', `${f} 前缀未登记`); continue; }
    if (!reg[pre].has(+num)) bad.set(pre + '-' + num, `${f} 码未登记`);
  }
}
bad.forEach((v, k) => fail(k, v));
console.log(`· 事件码前缀 ${prefixes} 个（${codeRows} 行），已定义码 ${codeTotal} 个，未登记 ${bad.size} 处，已用码数一致`);

// ---------- 5. 版本记录 ----------
const vers = [...read(MAIN).matchAll(/^> - \*\*v(\d+)\.(\d+)(?:\.(\d+))?(（当前）)?\*\*/gm)]
  .map(m => ({ v: `${+m[1]}.${+m[2]}${m[3] ? '.' + m[3] : ''}`, cur: !!m[4] }));
if (!vers.length) fail(MAIN, '未找到版本记录');
else {
  const keys = vers.map(x => x.v.split('.').map(Number));
  for (let i = 1; i < keys.length; i++) {
    const a = keys[i - 1], b = keys[i];
    for (let k = 0; k < 3; k++) {
      const x = a[k] || 0, y = b[k] || 0;
      if (y > x) break;
      if (y < x) { fail(MAIN, `版本记录乱序：v${vers[i - 1].v} → v${vers[i].v}`); break; }
    }
  }
  const cur = vers.filter(x => x.cur);
  if (cur.length !== 1) fail(MAIN, `「（当前）」标记应唯一，实际 ${cur.length} 个`);
  else if (cur[0].v !== vers[vers.length - 1].v) fail(MAIN, `「当前」不是最后一版（${cur[0].v}）`);
  console.log(`· 版本记录 ${vers.length} 条，当前 v${cur[0] ? cur[0].v : '?'}`);
}

// ---------- 6. 跨文档重复章节号（同命名空间；白名单放行） ----------
// 命名空间 = 章节号互相引用的 4 份文档；编程规范 / 两份预研 / 审计报告 / 微信专项使用独立编号，不参与。
const NS_DOCS = [MAIN, UI, FUNC, CODE];
const DUP_ALLOW = new Map([
  ['10', '功能归属总表 §10 沿用主文档 §10 编号（v3.9 拆分，历史引用无需改写）'],
  ['11', '事件码总表 §11.7 沿用主文档 §11.7 编号（v3.9 拆分，历史引用无需改写）'],
  ['25', '主文档与 UI 规范的「文档结束标记」同为 §25（仅结构标记，不被 § 引用）'],
  ['30', '主文档 §30 = 微信/小程序集成点；UI 规范 §30 = UI 实现架构（v3.11 起并存，跨文档引用须带文档名）']
]);
const topOwners = new Map();
for (const f of NS_DOCS) {
  const seen = new Set();
  for (const l of linesOf(f)) {
    const h = l.match(/^#{2,4} (\d+(?:\.\d+)*)[. ]/);
    if (!h) continue;
    if (seen.has(h[1])) fail(f, `文档内重复章节号 §${h[1]}`);
    seen.add(h[1]);
    const t = l.match(/^## (\d+)[. ]/);
    if (t) {
      if (!topOwners.has(t[1])) topOwners.set(t[1], new Set());
      topOwners.get(t[1]).add(f);
    }
  }
}
let dupConflicts = 0;
for (const [n, set] of topOwners) {
  if (set.size < 2 || DUP_ALLOW.has(n)) continue;
  dupConflicts++;
  fail([...set].map(f => path.basename(f)).join(' ↔ '), `跨文档重复章节号 §${n}（未在白名单；若属有意沿用，请在 DUP_ALLOW 登记理由）`);
}
const staleAllow = [...DUP_ALLOW.keys()].filter(k => !(topOwners.has(k) && topOwners.get(k).size > 1));
if (staleAllow.length) fail('tools/doc-lint.js', `DUP_ALLOW 含已不再重复的章节号 §${staleAllow.join('、§')}（应移除）`);
console.log(`· 跨文档章节号冲突 ${dupConflicts} 处（命名空间 ${NS_DOCS.length} 份；白名单 §${[...DUP_ALLOW.keys()].join('、§')}）`);

// ---------- 7. 服务 / 用例跨文档唯一性与索引一致（v3.15 增强） ----------
// 定义表：主文档 §5（服务）/ §6.1（用例）、UI 规范 §26.5（8 服务 / 11 用例）、微信专项 六 / 7.1（1 服务 / 9 用例）
const pickNames = (t, re, col = 0) => {
  const out = [];
  for (const r of t.rows) {
    const m = (r.cells[col] || '').match(re);
    if (m) out.push(m[1]);
  }
  return out;
};
// 索引行一格可能列多个名字（`A` / `B`），故取全部反引号标识符
const pickAll = (t, re, col = 0) => {
  const out = [];
  for (const r of t.rows) {
    for (const m of (r.cells[col] || '').matchAll(new RegExp(re.source.slice(1), 'g'))) out.push(m[1]);
  }
  return out;
};
const SVC = /^`([A-Z][A-Za-z0-9]*Service)`/;
const UC = /^`([A-Z][A-Za-z0-9]*UseCase)`/;
const SVC_ANY = /`([A-Z][A-Za-z0-9]*Service)`/;
const UC_ANY = /`([A-Z][A-Za-z0-9]*UseCase)`/;

const mainSvc = [], mainSvcIdx = [], mainUc = [], mainUcIdx = [];
for (const t of tablesOf(MAIN)) {
  if (inSec(t, sectionOf(MAIN, /^## 5\. /, /^### 5\.1 /))) {
    if (t.header.some(h => h.includes('定义位置'))) mainSvcIdx.push(...pickAll(t, SVC_ANY));
    else mainSvc.push(...pickNames(t, SVC));
  } else if (inSec(t, sectionOf(MAIN, /^### 6\.1 /, /^### 6\.2 /))) {
    if (t.header.some(h => h.includes('定义位置'))) mainUcIdx.push(...pickAll(t, UC_ANY));
    else mainUc.push(...pickNames(t, UC));
  }
}
const uiSvc = [], uiUc = [];
for (const t of tablesOf(UI)) {
  if (!inSec(t, sectionOf(UI, /^### 26\.5 /, /^## 27\. /))) continue;
  for (const r of t.rows) {
    if (r.cells[0] === '服务') uiSvc.push(...(r.cells[1].match(/`([A-Z][A-Za-z0-9]*Service)`/g) || []).map(s => s.slice(1, -1)));
    if (r.cells[0] === '应用') uiUc.push(...(r.cells[1].match(/`([A-Z][A-Za-z0-9]*UseCase)`/g) || []).map(s => s.slice(1, -1)));
  }
}
const wxSvc = [], wxUc = [];
for (const t of tablesOf(WX)) {
  if (inSec(t, sectionOf(WX, /^## 六、/, /^## 七、/))) {
    for (const r of t.rows) {
      const m = (r.cells[0] || '').match(SVC);
      if (m && !r.cells[0].includes('扩展')) wxSvc.push(m[1]); // 扩展行是既有服务的增量，不算新定义
    }
  } else if (inSec(t, sectionOf(WX, /^### 7\.1 /, /^### 7\.2 /))) {
    wxUc.push(...pickNames(t, UC));
  }
}

const uniq = (arr, label, file) => {
  const dup = [...new Set(arr.filter((x, i) => arr.indexOf(x) !== i))];
  if (dup.length) fail(file, `${label} 重复定义：${dup.join('、')}`);
  return new Set(arr);
};
const sMainSvc = uniq(mainSvc, '主文档 §5 服务', MAIN);
const sMainUc = uniq(mainUc, '主文档 §6.1 用例', MAIN);
const sUiSvc = uniq(uiSvc, 'UI 规范 §26.5 服务', UI);
const sUiUc = uniq(uiUc, 'UI 规范 §26.5 用例', UI);
const sWxSvc = uniq(wxSvc, '微信专项服务', WX);
const sWxUc = uniq(wxUc, '微信专项 §7.1 用例', WX);

const diffMsg = (a, b) => {
  const miss = [...a].filter(x => !b.has(x)), extra = [...b].filter(x => !a.has(x));
  return [miss.length ? `缺 ${miss.join('、')}` : '', extra.length ? `多 ${extra.join('、')}` : ''].filter(Boolean).join('；');
};
// 7.1 主文档定义表不得与 UI 规范重复定义（UI 服务/用例只在 UI 规范 §26.5 定义，主文档只允许索引行）
const dupUiSvc = [...sMainSvc].filter(n => sUiSvc.has(n));
const dupUiUc = [...sMainUc].filter(n => sUiUc.has(n));
if (dupUiSvc.length) fail(MAIN, `§5 定义表与 UI 规范 §26.5 重复定义服务：${dupUiSvc.join('、')}（应改为索引行）`);
if (dupUiUc.length) fail(MAIN, `§6.1 定义表与 UI 规范 §26.5 重复定义用例：${dupUiUc.join('、')}（应改为索引行）`);
// 7.2 跨文档索引表名称集合 == UI 规范 §26.5 定义集合
const idxSvc = new Set(mainSvcIdx), idxUc = new Set(mainUcIdx);
if (idxSvc.size !== sUiSvc.size || [...idxSvc].some(n => !sUiSvc.has(n))) fail(MAIN, `§5 跨文档索引与 UI 规范 §26.5 不一致：${diffMsg(idxSvc, sUiSvc) || '数量不符'}`);
if (idxUc.size !== sUiUc.size || [...idxUc].some(n => !sUiUc.has(n))) fail(MAIN, `§6.1 跨文档索引与 UI 规范 §26.5 不一致：${diffMsg(idxUc, sUiUc) || '数量不符'}`);
// 7.3 微信专项定义必须都在主文档摘要中（主文档为摘要 + 索引，专项为事实源）
const missWxSvc = [...sWxSvc].filter(n => !sMainSvc.has(n));
const missWxUc = [...sWxUc].filter(n => !sMainUc.has(n));
if (missWxSvc.length) fail(MAIN, `微信专项服务未在 §5 摘要：${missWxSvc.join('、')}`);
if (missWxUc.length) fail(MAIN, `微信专项用例未在 §6.1 摘要：${missWxUc.join('、')}`);
// 7.4 微信专项 §7.1 标题声明的用例数 == 实际行数
const wxDecl = (read(WX).match(/^### 7\.1 用例（(\d+) 个）/m) || [])[1];
if (wxDecl && +wxDecl !== sWxUc.size) fail(WX, `§7.1 声明用例 ${wxDecl} 个 ≠ 实际 ${sWxUc.size} 个`);
// 7.5 主文档 §5.1 分层上限表「当前」列 == 实际计数；用例总量声明（若有）== 实际计数
const coreSvc = sMainSvc.size, uiSvcN = sUiSvc.size, fullSvc = coreSvc + uiSvcN;
const coreUc = sMainUc.size, uiUcN = sUiUc.size, fullUc = coreUc + uiUcN;
for (const t of tablesOf(MAIN)) {
  if (!inSec(t, sectionOf(MAIN, /^### 5\.1 /, /^## 6\. /)) || !t.header.some(h => h.includes('程序集'))) continue;
  const norm = x => (x || '').replace(/\s+/g, '');
  const get = k => (t.rows.find(r => norm(r.cells[0]).startsWith(norm(k))) || { cells: [] }).cells[3];
  const decl = { 核心服务: coreSvc, 'UI 界面服务': uiSvcN, 全量口径: fullSvc };
  for (const [k, v] of Object.entries(decl)) {
    const cell = (get(k) || '').replace(/[^\d]/g, '');
    if (!cell) fail(MAIN, `§5.1 上限表缺少「${k}」当前值`);
    else if (+cell !== v) fail(MAIN, `§5.1「${k}」当前值 ${cell} ≠ 实际 ${v}`);
  }
}
const totM = read(MAIN).match(/服务 (\d+)\+(\d+)=(\d+)、用例 (\d+)\+(\d+)=(\d+)/);
if (totM) {
  const exp = [+totM[1], +totM[2], +totM[3], +totM[4], +totM[5], +totM[6]];
  const act = [coreSvc, uiSvcN, fullSvc, coreUc, uiUcN, fullUc];
  if (exp.some((x, i) => x !== act[i])) fail(MAIN, `§5.1 全量口径声明 ${exp.join(',')} ≠ 实际 ${act.join(',')}`);
}
console.log(`· 服务 ${coreSvc} + UI ${uiSvcN} = ${fullSvc}，用例 ${coreUc} + UI ${uiUcN} = ${fullUc}（跨文档唯一，索引一致）`);

// ---------- 8. 文档声明存在性（v3.50 增强；规划项跳过） ----------
const srcRoot = path.join(ROOT, 'src');
const srcTypes = new Set();
const srcProjects = new Set();
(function walkSrc(dir) {
  for (const ent of fs.readdirSync(dir, { withFileTypes: true })) {
    if (ent.name === 'obj' || ent.name === 'bin') continue;
    const p = path.join(dir, ent.name);
    if (ent.isDirectory()) { walkSrc(p); continue; }
    if (ent.name.endsWith('.cs')) {
      for (const m of fs.readFileSync(p, 'utf8').matchAll(/\b(?:class|record|interface|enum)\s+([A-Za-z_][A-Za-z0-9_]*)\b/g)) srcTypes.add(m[1]);
    } else if (ent.name.endsWith('.csproj')) srcProjects.add(ent.name.slice(0, -'.csproj'.length));
  }
})(srcRoot);
let svcChecked = 0, svcPlanned = 0, modDone = 0, modPartial = 0, modPlanned = 0, missingDecl = 0;
const svcSec = sectionOf(MAIN, /^## 5\. /, /^### 5\.1 /);
const modSec = sectionOf(MAIN, /^### 2\.1 /, /^## 3\. /);
for (const t of tablesOf(MAIN)) {
  if (inSec(t, svcSec) && t.header.some(h => h.includes('服务类'))) {
    for (const r of t.rows) {
      const m = (r.cells[0] || '').match(/^`([A-Z][A-Za-z0-9]*Service)`/);
      if (!m) continue;
      if (r.cells[0].includes('规划')) { svcPlanned++; continue; }
      svcChecked++;
      if (!srcTypes.has(m[1])) { missingDecl++; fail(MAIN, `L${r.line} §5 服务 ${m[1]} 未标「规划」但 src 无同名类型`); }
    }
  }
  if (inSec(t, modSec) && t.header.some(h => h.includes('落地状态'))) {
    const si = t.header.findIndex(h => h.includes('落地状态'));
    for (const r of t.rows) {
      if (!/^M\d\d$/.test((r.cells[0] || '').trim())) continue;
      const st = (r.cells[si] || '').trim();
      if (st.includes('规划')) { modPlanned++; continue; }
      if (st.includes('部分')) { modPartial++; continue; }
      modDone++;
      const proj = (r.cells[1] || '').replace(/`/g, '').trim();
      if (!srcProjects.has(proj)) { missingDecl++; fail(MAIN, `L${r.line} §2.1 模块 ${r.cells[0].trim()} 标「${st}」但 src 缺少 ${proj}.csproj`); }
    }
  }
}
if (!svcChecked && !modDone) fail('tools/doc-lint.js', '第 8 项未找到 §5 服务表或 §2.1 模块状态列');
console.log(`· 声明存在性：服务 ${svcChecked}/${svcChecked + svcPlanned}（规划 ${svcPlanned}）· 模块工程 已落地 ${modDone} / 部分 ${modPartial} / 规划 ${modPlanned} · 缺失 ${missingDecl}`);

// ---------- 9. F 编号引用存在性 + 文档地图版本一致性（v3.116 增强；审计 §7 第 4 条落地） ----------
// 9.1 F 编号：功能归属总表以外出现的 `Fnn` 必须能在 F01–Fmax 定义集中找到（定义集来自第 2 项）
const fBad = new Map();
for (const f of DOCS) {
  if (f === FUNC) continue;
  linesOf(f).forEach((l, i) => {
    for (const m of l.matchAll(/\bF(\d{2,3})\b/g)) {
      if (!fNums.includes(+m[1])) fBad.set(`${f}:L${i + 1}`, `${m[0]} 未在《功能归属总表》定义`);
    }
  });
}
fBad.forEach((v, k) => fail(k, v));
console.log(`· F 编号引用：${DOCS.length - 1} 份文档，未定义引用 ${fBad.size} 处（定义集 F01–F${fNums[fNums.length - 1] || 0}）`);

// 9.2 文档地图版本：表中「版本」列须等于该文档头部声明的当前版本；只校验头部声明了版本号的文档
const declaredVer = new Map([
  [MAIN, (read(MAIN).match(/^> - \*\*v([\d.]+)（当前）\*\*/m) || [])[1]],
  [UI, (linesOf(UI)[0].match(/规范 v([\d.]+)/) || [])[1]],
  ['docs/架构审计报告-v3.9.md', (linesOf('docs/架构审计报告-v3.9.md')[0].match(/内容 v([\d.]+)/) || [])[1]],
  [WX, (linesOf(WX)[0].match(/（v([\d.]+)，/) || [])[1]]
]);
const mapSec = sectionOf(MAIN, /^### 文档地图/, /^---$/);
let verOk = 0, verSkip = 0;
for (const t of tablesOf(MAIN)) {
  if (!inSec(t, mapSec)) continue;
  const vi = t.header.findIndex(h => h.includes('版本'));
  if (vi < 0) continue;
  for (const r of t.rows) {
    const c0 = (r.cells[0] || '').trim();
    const link = (c0.match(/\]\(\.\/([^)]+)\)/) || [])[1];
    const target = c0 === '本文档' ? MAIN : link ? path.posix.normalize('docs/' + link) : null;
    const want = target ? declaredVer.get(target) : null;
    if (!want) { verSkip++; continue; }
    const got = ((r.cells[vi] || '').match(/v(\d+\.\d+(?:\.\d+)?)/) || [])[1];
    if (!got) { fail(MAIN, `L${r.line} 文档地图「版本」列缺少版本号（应为 v${want}）`); continue; }
    verOk++;
    if (got !== want) fail(MAIN, `L${r.line} 文档地图版本 v${got} ≠ ${path.basename(target)} 头部声明的 v${want}`);
  }
}
if (!verOk) fail('tools/doc-lint.js', '第 9 项未匹配到「### 文档地图」版本表（或声明版本，规则失效）');
console.log(`· 文档地图版本：一致 ${verOk} 行，跳过 ${verSkip} 行（无头部版本声明 / 已归档）`);

// ---------- 汇总 ----------
console.log(errors ? `\n✗ 共 ${errors} 个问题` : '\n✓ 文档校验通过');
process.exit(errors ? 1 : 0);
