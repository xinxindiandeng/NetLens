/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 设计令牌副本（与 design/tokens/platform-tokens.json 对齐；v3.0 令牌源按 WCAG AA 校正对比度，本副本同步）
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
'use strict';
/* =========================================================================
 * 1. 设计令牌（与 design/tokens/platform-tokens.json 对齐；本文件内联副本仅作展示）
 *    每个平台 × 亮/暗两套：背景 / 表面 / 卡片 / 文本 / 描边 / 主色 等
 * ========================================================================= */
const TOKENS = {
  windows: {
    light: { bg:'#F3F3F3', surface:'#FFFFFF', surfaceAlt:'#F9F9F9', card:'#FFFFFF', text:'#1B1B1B', muted:'#5D5D5D', border:'#E0E0E0', divider:'#EDEDED', accent:'#0067C0', accentFg:'#FFFFFF', accentSoft:'#E6F1FB', accentText:'#005A9E', selected:'#CFE6F8', header:'#F3F3F3' },
    dark:  { bg:'#202020', surface:'#2B2B2B', surfaceAlt:'#272727', card:'#2D2D2D', text:'#FFFFFF', muted:'#C7C7C7', border:'#3D3D3D', divider:'#363636', accent:'#4CC2FF', accentFg:'#00263D', accentSoft:'#1F3342', accentText:'#7FD3FF', selected:'#263D4F', header:'#202020' }
  },
  linux: {
    light: { bg:'#F6F5F4', surface:'#FFFFFF', surfaceAlt:'#EBEBEB', card:'#FFFFFF', text:'#2E3436', muted:'#656E78', border:'#D8D6D3', divider:'#EBEBEB', accent:'#1C71D8', accentFg:'#FFFFFF', accentSoft:'#E3EFFC', accentText:'#1B6AC9', selected:'#D3E5FA', header:'#EBEBEB' },
    dark:  { bg:'#242424', surface:'#303030', surfaceAlt:'#2A2A2A', card:'#2F2F2F', text:'#FFFFFF', muted:'#B5B5B5', border:'#474747', divider:'#3D3D3D', accent:'#3584E4', accentFg:'#08182E', accentSoft:'#1F2E40', accentText:'#8AB8F0', selected:'#26405C', header:'#303030' }
  },
  macos: {
    light: { bg:'#ECECEE', surface:'rgba(255,255,255,0.8)', surfaceAlt:'rgba(245,245,247,0.84)', card:'#FFFFFF', text:'#1D1D1F', muted:'#636368', border:'rgba(0,0,0,0.12)', divider:'rgba(60,60,67,0.14)', accent:'#0071E3', accentFg:'#FFFFFF', accentSoft:'rgba(0,113,227,0.12)', accentText:'#0058C4', selected:'rgba(0,113,227,0.18)', header:'rgba(233,233,235,0.88)' },
    dark:  { bg:'#1E1E1E', surface:'rgba(42,42,44,0.88)', surfaceAlt:'rgba(35,35,37,0.88)', card:'#2C2C2E', text:'#F5F5F7', muted:'#A1A1A6', border:'rgba(255,255,255,0.14)', divider:'rgba(255,255,255,0.1)', accent:'#0A84FF', accentFg:'#06182E', accentSoft:'rgba(10,132,255,0.22)', accentText:'#6CB4FF', selected:'rgba(10,132,255,0.28)', header:'rgba(44,44,46,0.88)' }
  },
  android: {
    light: { bg:'#FEF7FF', surface:'#FEF7FF', surfaceAlt:'#F3EDF7', card:'#FFFFFF', text:'#1D1B20', muted:'#49454F', border:'#CAC4D0', divider:'#E7E0EC', accent:'#6750A4', accentFg:'#FFFFFF', accentSoft:'#EADDFF', accentText:'#4F378B', selected:'#E8DEF8', header:'#FEF7FF' },
    dark:  { bg:'#141218', surface:'#141218', surfaceAlt:'#1D1B20', card:'#211F26', text:'#E6E0E9', muted:'#CAC4D0', border:'#49454F', divider:'#2E2C33', accent:'#D0BCFF', accentFg:'#381E72', accentSoft:'#4A4458', accentText:'#D0BCFF', selected:'#4A4458', header:'#141218' }
  },
  ios: {
    light: { bg:'#F2F2F7', surface:'#FFFFFF', surfaceAlt:'#F2F2F7', card:'#FFFFFF', text:'#000000', muted:'#6B6B70', border:'rgba(60,60,67,0.18)', divider:'rgba(60,60,67,0.22)', accent:'#0062CC', accentFg:'#FFFFFF', accentSoft:'rgba(0,98,204,0.12)', accentText:'#0052AD', selected:'rgba(0,98,204,0.16)', header:'#F2F2F7' },
    dark:  { bg:'#000000', surface:'#1C1C1E', surfaceAlt:'#1C1C1E', card:'#1C1C1E', text:'#FFFFFF', muted:'#8E8E93', border:'rgba(84,84,88,0.5)', divider:'rgba(84,84,88,0.4)', accent:'#0A84FF', accentFg:'#06182E', accentSoft:'rgba(10,132,255,0.22)', accentText:'#4DA3FF', selected:'rgba(10,132,255,0.26)', header:'#000000' }
  },
  harmonyos: {
    light: { bg:'#F1F3F5', surface:'#FFFFFF', surfaceAlt:'#F7F8FA', card:'#FFFFFF', text:'#182431', muted:'#66707D', border:'#E2E5E9', divider:'#EDEFF2', accent:'#0A59F7', accentFg:'#FFFFFF', accentSoft:'#E6EEFF', accentText:'#0A59F7', selected:'#DCE8FF', header:'#F1F3F5' },
    dark:  { bg:'#000000', surface:'#121212', surfaceAlt:'#1A1A1A', card:'#1C1C1C', text:'#E8EAED', muted:'#9AA3AE', border:'#2C2C2E', divider:'#242426', accent:'#3D7DFF', accentFg:'#00173D', accentSoft:'#1B2740', accentText:'#7FA8FF', selected:'#20304D', header:'#000000' }
  }
};
/* v2.9 协议分区色带（ByteRegion）：六端共用同一组低饱和 tint，亮/暗各一套；与 platform-tokens.json 的 region* 令牌对齐 */
const REGION_TOKENS = {
  light: { regionLink:'#FBE3E3', regionNetwork:'#E1EEFF', regionTransport:'#E2F5E9', regionTls:'#FFEFD6', regionApp:'#EFE8FD', regionPadding:'#ECEDEF' },
  dark:  { regionLink:'#3A2323', regionNetwork:'#1D2C44', regionTransport:'#183126', regionTls:'#382C18', regionApp:'#2A2240', regionPadding:'#26292E' }
};
Object.keys(TOKENS).forEach(p => {
  Object.assign(TOKENS[p].light, REGION_TOKENS.light);
  Object.assign(TOKENS[p].dark, REGION_TOKENS.dark);
});

/* v3.15：强调色预设（外壳栏可切换；只覆盖 accent 系列令牌，其余仍随平台与亮暗主题走）
 * 每个预设给出亮 / 暗两套：accent 主色 · accentFg 主色上的文字 · accentSoft 浅底 · accentText 浅底上的文字 · selected 选中行底色 */
const ACCENT_PRESETS = [
  { id:'', name:'平台默认', light:null, dark:null },
  { id:'blue', name:'海洋蓝', light:{ accent:'#2563EB', accentFg:'#FFFFFF', accentSoft:'#E8EEFD', accentText:'#1D4ED8', selected:'#DCE7FD' }, dark:{ accent:'#6EA8FF', accentFg:'#0B1B33', accentSoft:'#1C2B45', accentText:'#9CC0FF', selected:'#213A5C' } },
  { id:'indigo', name:'靛蓝', light:{ accent:'#4F46E5', accentFg:'#FFFFFF', accentSoft:'#ECEBFD', accentText:'#4338CA', selected:'#E0DFFC' }, dark:{ accent:'#8B8CF8', accentFg:'#14123A', accentSoft:'#23224A', accentText:'#B3B4FF', selected:'#2B2A5C' } },
  { id:'teal', name:'青碧', light:{ accent:'#0F766E', accentFg:'#FFFFFF', accentSoft:'#E0F4F1', accentText:'#0F766E', selected:'#D2EEE9' }, dark:{ accent:'#2DD4BF', accentFg:'#052E2B', accentSoft:'#12332F', accentText:'#5EEAD4', selected:'#16403B' } },
  { id:'amber', name:'琥珀', light:{ accent:'#B45309', accentFg:'#FFFFFF', accentSoft:'#FDF0DD', accentText:'#92400E', selected:'#FBE7C8' }, dark:{ accent:'#F5B24C', accentFg:'#3A2503', accentSoft:'#3A2E16', accentText:'#F8CC7A', selected:'#4A3A1B' } },
  { id:'rose', name:'玫红', light:{ accent:'#BE123C', accentFg:'#FFFFFF', accentSoft:'#FCE7EC', accentText:'#9F1239', selected:'#FAD7DF' }, dark:{ accent:'#FB7185', accentFg:'#3B0713', accentSoft:'#3A1E26', accentText:'#FDA4AF', selected:'#4A2530' } },
  { id:'violet', name:'紫罗兰', light:{ accent:'#7C3AED', accentFg:'#FFFFFF', accentSoft:'#EFE8FD', accentText:'#6D28D9', selected:'#E6DBFB' }, dark:{ accent:'#A78BFA', accentFg:'#1E123D', accentSoft:'#2C2445', accentText:'#C4B5FD', selected:'#382C55' } }
];
function accentPreset(id){ return ACCENT_PRESETS.find(a => a.id === (id || '')) || ACCENT_PRESETS[0]; }
/* 当前平台 × 主题的令牌（叠加用户选的强调色预设） */
function tokensOf(platform, theme, accent){
  const base = TOKENS[platform][theme], ap = accentPreset(accent), ov = ap && ap[theme];
  return ov ? Object.assign({}, base, ov) : base;
}

/* 状态语义色（归属徽标 / 诊断 / 迟到标记），仅随亮暗主题变化 */
const STATUS = {
  light: { okBg:'#E3F4E8', okFg:'#1A7F37', hiBg:'#E7EEFF', hiFg:'#1D4ED8', infBg:'#FFF1D6', infFg:'#92400E', unkBg:'#ECEFF3', unkFg:'#5B6573', badBg:'#FDE8E6', badFg:'#B42318', lateBg:'#FFF4D6', lateFg:'#8A5A00' },
  dark:  { okBg:'#1C3326', okFg:'#5FD68A', hiBg:'#1B2A45', hiFg:'#8AB4FF', infBg:'#3A2E16', infFg:'#F2C15C', unkBg:'#2A2E35', unkFg:'#A9B3C0', badBg:'#3B1F1D', badFg:'#FF8A80', lateBg:'#3A2F16', lateFg:'#F5C95C' }
};
