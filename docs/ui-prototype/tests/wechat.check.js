/* 微信与小程序工作台自检（无框架）：node tests/wechat.check.js
 * 直接加载真实的 data 层与页面脚本（不复制逻辑），断言「门控 / 页签 / 解码门禁 / 对比 / 存储 / 画像 / 渲染」。
 * 覆盖 UI 规范 §32（验收 1–15）对应的数据与渲染口径；不依赖浏览器 DOM。 */
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..');
const files = [
  'js/data/packets.js', 'js/data/capture.js', 'js/core/state.js', 'js/core/ui-kit.js',
  'js/data/panel-data.js', 'js/data/wechat.js', 'js/pages/wechat.js'
];

const asserts = `
function ok(cond, msg){ if (!cond) { throw new Error('FAIL: ' + msg); } console.log('ok  ' + msg); }

// 1. 页面路由与通道隔离（一个页面四页签，不是第四条抓包通道）
ok(PAGE_CHANNEL.wechat === undefined, '微信页不在 PAGE_CHANNEL：不是第四条抓包通道');
ok(Object.keys(CHANNELS).length === 3 && Object.keys(PAGE_CHANNEL).length === 3, '仍为三通道 nic / app / web');
ok(PAGE_NAME.wechat === '微信与小程序', '页面名登记为「微信与小程序」');
ok(WX_TABS.length === 4 && WX_TABS.map(t => t[0]).join(',') === 'flow,packages,source,links', '四页签：流量 / 小程序包 / 源码 / 关联');
ok(WX_TABS.every(t => !!WX_TAB_NAME[t[0]]), '每个页签都有中文名');

// 2. 门控与状态机（§32.1 / §32.9）
ok(wxGateState(true, false) === 'consent', '未同意授权 → 只显示授权页');
ok(wxGateState(false, true) === 'disabled', 'M23 禁用 → 占位说明');
ok(wxGateState(true, true) === 'ready', '已授权且模块启用 → 工作台');
ok(wxAllowed('consent', 'agree') && !wxAllowed('consent', 'import'), '未授权：可同意，禁止导入 / 探测');
ok(wxAllowed('discovered', 'unpack') && !wxAllowed('discovered', 'source'), '已发现：可解包，禁止源码查看');
ok(!wxAllowed('unpacking', 'delete') && wxAllowed('unpacking', 'cancel'), '解包中：只可取消，不可删除');
ok(wxAllowed('unpacked', 'compare') && wxAllowed('unpacked', 'export') && !wxAllowed('unpacked', 'repackage'), '已解包：可对比 / 导出，禁止重打包');
ok(wxAllowed('failed', 'retry') && !wxAllowed('failed', 'source'), '失败：可重试，无产物不可看源码');
ok(wxAllowed('storage', 'delete-package') && wxAllowed('storage', 'clear-cache') && wxAllowed('storage', 'save-retention'), '存储面板：可删包 / 清缓存 / 保存保留策略');

// 3. 环境条与包数据
ok(/^\\d+\\.\\d+\\.\\d+/.test(WX_ENV.version) && WX_ENV.roles.length === 4, '环境：版本 + 4 个进程角色');
ok(WX_ENV.caps.some(c => c.label.indexOf('MMTLS') >= 0 && c.neutral), '能力徽标含「MMTLS 仅元数据」中性徽标');
ok(WX_PACKAGES.every(p => ['wxapkg','V1MMWX','DevTools'].indexOf(p.format) >= 0), '包格式限定 wxapkg / V1MMWX / DevTools');
ok(WX_PACKAGES.every(p => !!WX_STATUS[p.status]), '每个包状态都有徽标映射');
ok(wxValidAppId('wx7f3a9c2e1b4d6a80') && !wxValidAppId('wx7f3a9c') && !wxValidAppId('xx7f3a9c2e1b4d6a80'), 'V1MMWX appid 校验 ^wx[0-9a-f]{16}$');
ok(WX_PACKAGES.some(p => p.profile === 'custom' && p.status === 'unpacked'), '存在手动画像解包样本（包行显示手动画像徽标）');
ok(WX_PACKAGES.some(p => p.status === 'failed' && p.error === 'WX-3004' && !!p.errorText), '失败包带错误码与建议文案');
ok(WX_PACKAGES.some(p => p.status === 'unpacking' && p.progress > 0 && !!p.stage), '解包中包带阶段与进度');

// 4. 流量分类与解码门禁
ok(WX_FLOW.length === 15 && wxFilterFlow(WX_FLOW, 'all').length === WX_FLOW.length, '流量全量 ' + WX_FLOW.length + ' 条（v3.18 扩量后 ≥ 15）');
ok(wxFilterFlow(WX_FLOW, 'MMTLS').length === 5 && wxFilterFlow(WX_FLOW, '小程序').length === 3, '分类计数：MMTLS 5 / 小程序 3');
ok(WX_FLOW.filter(r => r.kind === 'MMTLS').every(r => !wxRowDecryptable(r) && r.decrypt === '仅元数据'), 'MMTLS 行仅元数据且不可解密（无解密按钮）');
ok(WX_FLOW.filter(r => r.decrypt === '已解密').every(r => wxRowDecryptable(r) && r.layers.length >= 3 && !!r.keySource), '已解密行有分层 chips 与密钥来源');
ok(WX_FLOW.filter(r => r.decrypt === '未解密' && r.kind !== 'MMTLS').every(r => !!r.reason), '未解密行给出原因（不提供绕过）');
ok(wxFlowCounts(WX_FLOW).all === WX_FLOW.length, '分类计数合计 = 全量');

// 5. 关联
const L = wxLinks(WX_FLOW, WX_PACKAGES);
ok(L.groups.length === 2 && L.total === 3 && L.linked === 2 && L.unlinked === 1, '关联：2 组 / 3 条小程序请求 / 已关联 2 / 未关联 1');
ok(L.groups.every(g => g.pkgId && g.routes.length > 0), '关联分组带包 id 与页面路由');

// 6. 源码与风险
ok(WX_FILES.p1.length === 10 && WX_FILES.p2.length === 11 && WX_FILES.p5.length === 3, '三个已解包包的文件清单');
ok(wxFileText(WX_FILES.p1[0], true).indexOf('\\n') > 0 && wxFileText(WX_FILES.p1[0], false).indexOf('\\n') === -1, 'JS 解码后多行、原文单行');
ok(wxFileText(WX_FILES.p1.find(f => f.type === 'bin'), true) === null, '二进制文件不渲染文本');
ok(WX_RISKS.p1.length === 2 && WX_RISKS.p1.every(r => r.code.indexOf('WX-R0') === 0 && !!r.file && r.line > 0), '风险发现含规则码 / 文件 / 行号');
ok(wxHexDump('abc').indexOf('00000000') === 0, 'Hex 视图带偏移行');

// 7. 跨版本包对比
const d0 = wxDiffFiles(WX_FILES.p1, WX_FILES.p2, false);
ok(d0.counts.added === 2 && d0.counts.removed === 1 && d0.counts.modified === 4 && d0.counts.unchanged === 5, '对比计数：新增 2 / 删除 1 / 修改 4 / 未变 5');
ok(d0.rows.length === 7 && d0.rows.every(r => r.kind !== 'unchanged'), '默认不显示未变文件（7 行）');
ok(d0.sizeDelta === d0.rows.reduce((s, r) => s + r.sizeDelta, 0), '总大小变化 = 各差异项之和');
const binRow = d0.rows.find(r => r.path === 'assets/logo.png');
ok(binRow && binRow.binary && binRow.plus === 0 && binRow.minus === 0 && binRow.sizeDelta === 2048, '二进制项只显示大小变化（+2048 B，无行数增减）');
const d1 = wxDiffFiles(WX_FILES.p1, WX_FILES.p2, true);
ok(d1.rows.length === 12 && d1.counts.unchanged === 5, '打开「显示未变文件」后 12 行');
const same = wxDiffFiles(WX_FILES.p1, WX_FILES.p1, false);
ok(same.rows.length === 0 && same.sizeDelta === 0, '相同包对比：无差异');

// 8. 存储与保留策略
const u0 = wxStorageUsage(WX_PACKAGES);
ok(u0.count === 7 && u0.totalBytes === u0.pkgBytes + u0.artifactBytes + u0.cacheBytes && u0.pkgBytes > 0, '存储用量 = 包体 + 产物 + 缓存');
ok(wxRetentionErrors({ maxPackages:0, maxAgeDays:30, maxCacheBytes: 1048576 }).length === 1, '保留策略校验：最大包数非法');
ok(wxRetentionErrors({ maxPackages:50, maxAgeDays:0, maxCacheBytes: 1048576 }).length === 1, '保留策略校验：保留天数非法');
ok(wxApplyRetention({ maxPackages:80, maxAgeDays:14, maxCacheBytes: 104857600 }).ok && WX_RETENTION.maxPackages === 80 && WX_RETENTION.maxAgeDays === 14, '保留策略保存生效（retention_v1）');
ok(!wxApplyRetention({ maxPackages:1, maxAgeDays:1, maxCacheBytes: 1024 }).ok && WX_RETENTION.maxPackages === 80, '非法缓存上限被拒且不改写原值');

// 9. 手动画像校验（W13：字段级错误，失败不开始解密）
const pv = wxValidateProfile(WX_FORM.profile);
ok(pv.ok && pv.profile.kdf === 'pbkdf2-hmac-sha1', '默认画像合法');
const bad = wxValidateProfile('{ "magic": "BAD", "headerLen": 12, "kdf": "md5", "iterations": 0, "offset": 2 }');
ok(!bad.ok && bad.errors.length >= 4 && bad.errors.every(e => !!e.field && !!e.msg), '非法画像字段级报错（魔数 / 头长度 / KDF / 偏移）');
ok(!wxValidateProfile('not json').ok && wxValidateProfile('not json').errors[0].field === 'JSON', '非 JSON 画像报错');

// 10. 删除单包（级联清理）与清缓存
const before = wxStorageUsage(WX_PACKAGES);
const del = wxDeletePackage('p6');
ok(del && del.id === 'p6' && WX_PACKAGES.length === 6, '删除单包 p6');
const after = wxStorageUsage(WX_PACKAGES);
ok(after.count === before.count - 1 && after.pkgBytes === before.pkgBytes - del.size, '删除后用量同步减少（包体 / 产物 / 缓存一并清理）');
ok(wxDeletePackage('nope') === null, '删除不存在的包返回 null');
WX_PACKAGES.forEach(p => { p.cacheBytes = 0; });
ok(wxStorageUsage(WX_PACKAGES).cacheBytes === 0, '清空解码缓存后缓存用量归零');

// 11. 渲染函数（无 DOM：只验证关键结构/文案与门控）
state.wxConsent = false;
const consentHtml = renderWechatDesktop();
ok(consentHtml.indexOf('使用前确认') >= 0 && consentHtml.indexOf('同意并继续') >= 0, '未授权只渲染授权页');
ok(consentHtml.indexOf('喜茶点单') < 0 && consentHtml.indexOf('wx-decode') < 0, '授权页不渲染任何包 / 流量数据');
state.wxConsent = true;
state.wxTab = 'flow';
const flowHtml = renderWechatDesktop();
ok(flowHtml.indexOf('微信 4.0.3.21') >= 0 && flowHtml.indexOf('已授权') >= 0 && flowHtml.indexOf('MMTLS') >= 0, '流量页渲染环境条与 MMTLS 徽标');
ok(flowHtml.indexOf('wx-decode-view') >= 0 && flowHtml.indexOf('解码侧栏') >= 0, '选中已解密行渲染解码侧栏与视图切换');
state.wxFlowId = 3101;
const mmHtml = renderWechatDesktop();
ok(mmHtml.indexOf('MMTLS 已加密') >= 0 && mmHtml.indexOf('加载 Key Log') < 0 && mmHtml.indexOf('wx-decode-view') < 0, 'MMTLS 行侧栏：仅元数据，无解密 / Key Log 入口');
state.wxFlowId = 3104;
const unHtml = renderWechatDesktop();
ok(unHtml.indexOf('证书固定') >= 0 && unHtml.indexOf('加载 Key Log') >= 0, '未解密行：原因 + 加载 Key Log 入口');
state.wxFlowId = 3102;
state.wxTab = 'packages';
const pkgHtml = renderWechatDesktop();
ok(pkgHtml.indexOf('手动画像') >= 0 && pkgHtml.indexOf('WX-3004') >= 0 && pkgHtml.indexOf('wx-progress') >= 0, '包页渲染手动画像 / 失败码 / 解包进度');
ok(pkgHtml.indexOf('wx-appid-save') >= 0 && pkgHtml.indexOf('高级：手动指定画像') >= 0, '包页渲染行内 appid 校验与高级画像入口');
state.wxTab = 'source';
const srcHtml = renderWechatDesktop();
ok(srcHtml.indexOf('wx-tree') >= 0 && srcHtml.indexOf('清单') >= 0 && srcHtml.indexOf('风险') >= 0, '源码页渲染文件树 + 清单 + 风险');
state.wxCompareOpen = true;
const cmpHtml = renderWechatDesktop();
ok(cmpHtml.indexOf('新增 2') >= 0 && cmpHtml.indexOf('删除 1') >= 0 && cmpHtml.indexOf('修改 4') >= 0, '对比视图渲染新增 / 删除 / 修改计数');
state.wxCompareOpen = false;
state.wxStorageOpen = true;
const stHtml = renderWechatDesktop();
ok(stHtml.indexOf('小程序存储与清理') >= 0 && stHtml.indexOf('保留策略') >= 0 && stHtml.indexOf('清空解码缓存') >= 0, '存储面板渲染用量 / 删除 / 清缓存 / 保留策略');
state.wxStorageOpen = false;
state.wxProfileOpen = true;
const prHtml = renderWechatDesktop();
ok(prHtml.indexOf('手动指定格式画像') >= 0 && prHtml.indexOf('使用画像并解包') >= 0, '手动画像对话框渲染');
state.wxProfileOpen = false;
state.wxTab = 'links';
ok(renderWechatDesktop().indexOf('关联本会话') >= 0, '关联页渲染');
state.wxModuleEnabled = false;
ok(renderWechatDesktop().indexOf('模块未启用') >= 0, '模块禁用渲染占位说明');
state.wxModuleEnabled = true;
state.wxTab = 'packages';
state.platform = 'android';
ok(renderWechatMobile().indexOf('移动端只读子集') >= 0 && renderWechatMobile().indexOf('wx-m-card') >= 0, '移动端渲染只读子集（包卡片 + 说明）');

// 12. 深链参数（?page=wechat&wx=source&pkg=p2&file=...）
state.wxTab = 'flow'; state.wxPkgId = 'p1'; state.wxFile = 'app.js';
wxApplyQuery({ get: k => ({ wx:'source', pkg:'p2', file:'pages/pay/pay.js' })[k] });
ok(state.wxTab === 'source' && state.wxPkgId === 'p2' && state.wxFile === 'pages/pay/pay.js', '深链参数 wx / pkg / file 生效');

console.log('\\n微信与小程序工作台自检通过');
`;

const src = 'let mulberry32 = () => () => 0.5;\n'
  + files.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n')
  + asserts;
eval(src);   /* eslint-disable-line no-eval */
