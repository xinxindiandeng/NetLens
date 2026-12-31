/* 令牌对比度自检（无框架）：node tests/contrast.check.js
 * 校验 design/tokens/platform-tokens.json（唯一来源）与 js/data/tokens.js 展示副本一致，
 * 且六端 × 亮暗的 6 组前景 / 背景、7 档强调色预设全部达到 WCAG AA（≥ 4.5 : 1）。
 * 计算口径与规范面板 js/pages/spec.js 的 contrastRatio / contrastRows 相同（半透明令牌先叠到底色）。 */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const tokenJsonPath = path.join(root, '..', '..', 'design', 'tokens', 'platform-tokens.json');
const src = fs.readFileSync(path.join(root, 'js/data/tokens.js'), 'utf8');
const json = JSON.parse(fs.readFileSync(tokenJsonPath, 'utf8'));

const asserts = `
function ok(cond, msg){ if (!cond) { throw new Error('FAIL: ' + msg); } console.log('ok  ' + msg); }
function _parseColor(str){
  const s = String(str || '').trim();
  if (s.charAt(0) === '#') {
    let h = s.slice(1);
    if (h.length === 3) h = h.split('').map(c => c + c).join('');
    return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16), 1];
  }
  const m = s.match(/rgba?\\(([^)]+)\\)/);
  if (m) { const p = m[1].split(',').map(x => parseFloat(x)); return [p[0], p[1], p[2], p.length > 3 ? p[3] : 1]; }
  return [0, 0, 0, 1];
}
function _blend(fg, bg){ const a = fg[3]; return [fg[0] * a + bg[0] * (1 - a), fg[1] * a + bg[1] * (1 - a), fg[2] * a + bg[2] * (1 - a), 1]; }
function _lum(c){ const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]); }
function contrastRatio(fgStr, bgStr, baseStr){
  const base = _parseColor(baseStr || bgStr);
  let bg = _parseColor(bgStr), fg = _parseColor(fgStr);
  bg = bg[3] < 1 ? _blend(bg, base) : [bg[0], bg[1], bg[2], 1];
  fg = _blend(fg, bg);
  const l1 = _lum(fg), l2 = _lum(bg);
  return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
}
const ROWS = [['正文 / 背景','text','bg'], ['正文 / 表面','text','surface'], ['次要文字 / 背景','muted','bg'], ['主按钮文字 / 主色','accentFg','accent'], ['强调文字 / 浅底','accentText','accentSoft'], ['选中行 / 正文','text','selected']];
const PLATS = ['windows','linux','macos','android','ios','harmonyos'];
const THEMES = ['light','dark'];

// 1. 令牌源结构：六端 × 亮暗，版本 v3.0
ok(PLATS.every(p => TOKENS[p] && TOKENS[p].light && TOKENS[p].dark), '副本覆盖六端 × 亮暗');
ok(String(TOKENS_VERSION) === '3.0', '令牌源版本 = 3.0');
ok(PLATS.every(p => THEMES.every(t => ROWS.every(r => typeof TOKENS[p][t][r[1]] === 'string' && typeof TOKENS[p][t][r[2]] === 'string'))), '副本六组前景 / 背景令牌齐全');

// 2. 副本与唯一来源一致（逐键比对）
let mismatch = [];
PLATS.forEach(p => THEMES.forEach(t => Object.keys(TOKENS[p][t]).forEach(k => {
  if (TOKENS[p][t][k] !== TOKENS_JSON[p][t][k]) mismatch.push(p + '/' + t + '/' + k + ': ' + TOKENS[p][t][k] + ' ≠ ' + TOKENS_JSON[p][t][k]);
})));
ok(mismatch.length === 0, 'js/data/tokens.js 副本与 platform-tokens.json 逐键一致' + (mismatch.length ? '（' + mismatch.join('; ') + '）' : ''));

// 3. 六端 × 亮暗 6 组对比度全部 ≥ 4.5 : 1
let minRatio = 99, worst = '';
PLATS.forEach(p => THEMES.forEach(t => {
  const tk = TOKENS[p][t];
  ROWS.forEach(r => {
    const ratio = contrastRatio(tk[r[1]], tk[r[2]], tk.bg);
    if (ratio < minRatio) { minRatio = ratio; worst = p + '/' + t + '/' + r[0]; }
    ok(ratio >= 4.5, p + ' ' + t + ' · ' + r[0] + ' = ' + ratio.toFixed(2) + ' : 1 ≥ 4.5');
  });
}));
ok(minRatio >= 4.5, '12 组令牌最低对比度 = ' + minRatio.toFixed(2) + ' : 1（' + worst + '）');

// 4. 强调色预设：7 档（平台默认 + 6 档），每档亮暗都达标
ok(ACCENT_PRESETS.length === 7 && ACCENT_PRESETS[0].id === '' && ACCENT_PRESETS[0].light === null, '强调色预设 7 档，首项为平台默认');
ACCENT_PRESETS.filter(a => a.id).forEach(a => THEMES.forEach(t => {
  const tk = Object.assign({}, TOKENS.windows[t], a[t]);
  ok(contrastRatio(tk.accentFg, tk.accent, tk.bg) >= 4.5, '预设 ' + a.name + ' ' + t + ' · 主按钮文字 / 主色 = ' + contrastRatio(tk.accentFg, tk.accent, tk.bg).toFixed(2));
  ok(contrastRatio(tk.accentText, tk.accentSoft, tk.bg) >= 4.5, '预设 ' + a.name + ' ' + t + ' · 强调文字 / 浅底 = ' + contrastRatio(tk.accentText, tk.accentSoft, tk.bg).toFixed(2));
  ok(contrastRatio(tk.text, tk.selected, tk.bg) >= 4.5, '预设 ' + a.name + ' ' + t + ' · 选中行 / 正文 = ' + contrastRatio(tk.text, tk.selected, tk.bg).toFixed(2));
}));

// 5. tokensOf / accentPreset 行为
ok(tokensOf('ios', 'light', 'teal').accent === '#0F766E' && tokensOf('ios', 'light', 'teal').bg === '#F2F2F7', 'tokensOf：预设只覆盖 accent 系列，其余令牌随平台');
ok(tokensOf('macos', 'dark', '').accent === '#0A84FF' && tokensOf('macos', 'dark', '').accentFg === '#06182E', 'tokensOf：平台默认保留 macOS 暗色主色 + 深色主按钮文字');
ok(accentPreset('nope').id === '' && tokensOf('linux', 'light', 'nope').accent === '#1C71D8', 'accentPreset：未知预设回落到平台默认');

console.log('\\n令牌对比度自检通过（最低 ' + minRatio.toFixed(2) + ' : 1）');
`;

eval('const TOKENS_JSON = ' + JSON.stringify({
  windows: { light: json.platforms.windows.tokens.light, dark: json.platforms.windows.tokens.dark },
  linux: { light: json.platforms.linux.tokens.light, dark: json.platforms.linux.tokens.dark },
  macos: { light: json.platforms.macos.tokens.light, dark: json.platforms.macos.tokens.dark },
  android: { light: json.platforms.android.tokens.light, dark: json.platforms.android.tokens.dark },
  ios: { light: json.platforms.ios.tokens.light, dark: json.platforms.ios.tokens.dark },
  harmonyos: { light: json.platforms.harmonyos.tokens.light, dark: json.platforms.harmonyos.tokens.dark }
}) + ';\nconst TOKENS_VERSION = ' + JSON.stringify(json.version) + ';\n' + src + '\n' + asserts);
