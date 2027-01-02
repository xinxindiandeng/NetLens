/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 右侧设计规范面板
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 10. 右侧设计规范面板
 * ========================================================================= */
/* v3.15：对比度自检（WCAG 2.1 AA：正文 ≥ 4.5:1；大字 / 图形 ≥ 3:1）——纯函数，直接对当前令牌求值 */
function _parseColor(str){
  if (!str) return null;
  const s = String(str).trim();
  let m = /^#([0-9a-f]{3})$/i.exec(s);
  if (m) return [parseInt(m[1][0] + m[1][0], 16), parseInt(m[1][1] + m[1][1], 16), parseInt(m[1][2] + m[1][2], 16), 1];
  m = /^#([0-9a-f]{6})$/i.exec(s);
  if (m) return [parseInt(m[1].slice(0, 2), 16), parseInt(m[1].slice(2, 4), 16), parseInt(m[1].slice(4, 6), 16), 1];
  m = /^rgba?\(([^)]+)\)$/i.exec(s);
  if (m){
    const p = m[1].split(',').map(x => parseFloat(x));
    return [p[0] || 0, p[1] || 0, p[2] || 0, p.length > 3 ? p[3] : 1];
  }
  return null;
}
function _blend(fg, bg){
  const a = fg[3] == null ? 1 : fg[3];
  return [fg[0] * a + bg[0] * (1 - a), fg[1] * a + bg[1] * (1 - a), fg[2] * a + bg[2] * (1 - a), 1];
}
function _lum(c){
  const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
  return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]);
}
function contrastRatio(fgStr, bgStr, baseStr){
  const base = _parseColor(baseStr || bgStr);
  let bg = _parseColor(bgStr), fg = _parseColor(fgStr);
  if (!bg || !fg || !base) return 0;
  bg = bg[3] < 1 ? _blend(bg, base) : [bg[0], bg[1], bg[2], 1];
  fg = _blend(fg, bg);
  const l1 = _lum(fg), l2 = _lum(bg);
  return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
}
function contrastRows(tk){
  const rows = [
    ['正文 / 背景', tk.text, tk.bg],
    ['正文 / 表面', tk.text, tk.surface],
    ['次要文字 / 背景', tk.muted, tk.bg],
    ['主按钮文字 / 主色', tk.accentFg, tk.accent],
    ['强调文字 / 浅底', tk.accentText, tk.accentSoft],
    ['选中行 / 正文', tk.text, tk.selected]
  ];
  return rows.map(([label, fg, bg]) => {
    const r = contrastRatio(fg, bg, tk.bg);
    const lvl = r >= 4.5 ? 'ok' : (r >= 3 ? 'warn' : 'bad');
    return { label, ratio: Math.round(r * 100) / 100, lvl };
  });
}
function renderSpec(){
  const p = state.platform, m = META[p], t = state.theme, tk = tokensOf(p, t, state.accent);
  const prefTag = state.themePref === 'system' ? '（跟随系统）' : '';
  const ap = accentPreset(state.accent);
  const sw = [['主色 accent', tk.accent],['背景 bg', tk.bg],['表面 surface', tk.surface],['卡片 card', tk.card],['正文 text', tk.text],['次要 muted', tk.muted],['描边 border', tk.border]];
  const kvRows = [
    ['圆角', m.radius], ['字体', m.fontLabel], ['密度', m.density], ['最小触控', m.target],
    ['导航', m.nav], ['窗口/标题栏', m.win], ['动效', m.motion], ['复选形状', m.checkShape + '形'], ['强调色', ap.name + (state.accent ? '（预设）' : '')]
  ];
  return '<div class="sp-head"><span class="sp-kicker">设计规范 · ' + (t === 'light' ? '亮色' : '暗色') + prefTag + '</span>'
    + '<h2>' + esc(m.name) + '<small>' + esc(m.style) + '</small></h2>'
    + '<p>' + esc(m.form) + '</p></div>'
    + '<div class="sp-group"><h4>设计令牌（' + (t === 'light' ? 'light' : 'dark') + '）</h4><div class="swatches">'
    + sw.map(([n, v]) => '<div class="sw"><i style="background:' + v + '"></i><div><b>' + esc(n) + '</b><span>' + esc(v) + '</span></div></div>').join('')
    + '</div></div>'
    + '<div class="sp-group"><h4>对比度自检（WCAG AA · 正文 ≥ 4.5 : 1）</h4><div class="ct-list">'
    + contrastRows(tk).map(r => '<div class="ct-row"><span class="ct-name">' + esc(r.label) + '</span><span class="ct-ratio">' + r.ratio.toFixed(2) + ' : 1</span><span class="ct-badge ct-' + r.lvl + '">' + (r.lvl === 'ok' ? 'AA' : r.lvl === 'warn' ? '大字' : '不足') + '</span></div>').join('')
    + '</div><p class="ct-note">按当前令牌实时计算（含强调色预设）；带透明度令牌先叠到底色再求比值。</p></div>'
    + '<div class="sp-group"><h4>平台形态</h4><dl class="sp-kv">'
    + kvRows.map(([k, v]) => '<dt>' + k + '</dt><dd>' + esc(v) + '</dd>').join('')
    + '</dl></div>'
    + '<div class="sp-group"><h4>当前页面 · ' + esc(PAGE_NAME[state.page]) + '</h4><p>' + esc(m.notes[state.page] || '移动端子集：只读面板按能力下发（W5），发送/改写类面板仅桌面端。') + '</p></div>'
    + '<div class="sp-group"><h4>工作台结构（v3.15 · §26 / §27 / §30）</h4><dl class="sp-kv">'
    + '<dt>命令面板（v3.15 · Ctrl/⌘+K）</dt><dd>顶栏搜索图标或 Ctrl/⌘+K 打开：一个浮层统一搜索跳转页面（抓包工作台 / 应用抓包 / Web 抓包 / 归属诊断 / 微信与小程序）· 打开右侧面板（当前通道全部面板）· 常用动作 19 项（开始 / 停止 / 挂机 / 重新开始 / 清空抓包、捕获过滤、获取系统进程、代理设置、会话管理、配置中心、新建 / 保存 / 导出会话、显示与隐藏左侧列表、切换批量解码、打开字节查看器、切换主题、展开 / 收起功能坞）；最近执行的命令置顶为「最近使用」分组（最多 5 条）；↑/↓ 选择、Enter 执行、Esc 关闭，输入焦点与选中项在重渲染后保持</dd>'
    + '<dt>视觉基准（v3.15）</dt><dd>外壳中性炭底 + 极弱单色顶光（无蓝紫渐变）；图标轨与主区同底退后、仅选中项用主色浅底 + 左侧强调条，标签 10px；层级靠亮度微差与 1px 发丝描边；主题三态（亮色 / 暗色 / 跟随系统，跟随 prefers-color-scheme）；强调色 7 档预设（平台默认 + 海洋蓝 / 靛蓝 / 青碧 / 琥珀 / 玫红 / 紫罗兰，仅覆盖 accent 系列令牌）；规范面板实时计算 WCAG AA 对比度（正文 / 表面 / 次要文字 / 主按钮 / 强调文字 / 选中行）；纯图标按钮带 aria-label / title，当前页 aria-current；窗口内键盘焦点统一 2px 主色描边；弹窗 / 菜单 / 命令面板短促进入动效并支持 prefers-reduced-motion；表格空态为图标 + 说明块</dd>'
    + '<dt>导航与工具菜单（v3.13）</dt><dd>左侧导航收为 64px 图标轨（图标 + 9.5px 标签 + 通道采集点 + 悬停提示）：抓包工作台（网卡）/ 应用抓包 / Web 抓包 / 归属诊断 / 微信小程序 / 会话 / 配置；一页对应一条通道，进页面即载入该通道自己的会话、采集开关与筛选；原左栏面板收进主工具栏右侧的「分类管理 / 分析 / 改写 / 发送 / 服务 / 工具」六组二级菜单，点选后面板进入右侧功能坞，当前通道不可用的面板不出现</dd>'
    + '<dt>顶栏（v3.13）</dt><dd>合并旧「会话条 + 目标条」为单行 42px 顶栏：会话（采集点 + 名称 + 通道 / 只读标签，点击打开会话管理）· 目标摘要（网卡 / 应用 / Web 代理，主行 + 次行统计，悬停看完整）· 右侧图标入口（捕获过滤 / 代理设置 / 列表显示隐藏 / 配置中心）</dd>'
    + '<dt>网卡工作台（v3.13 · easytshark）</dt><dd>左侧分组导航：数据包（全部 / ARP / ICMP / ICMPv6）· 通信会话（TCP / UDP / DNS / HTTP / SSL·TLS / SSH）· 进程分析 · 统计分析（IP / 协议 / 国家），每项带实时计数；上方过滤表达式输入框 +「查找」按钮 + 快捷表达式 chips（TCP / UDP / DNS / TLS / HTTP / ARP）；数据包表列：序号 / 时间 / 源 IP + 归属地 / 源端口 / 目的 IP + 归属地 / 目的端口 / 协议 / 长度 / 信息 / 操作；表下分页条（共 N 条 · 页码 · 每页 50/100/200 条）；底部协议解析树 + Hex/ASCII 字节面板（可收起）；左侧网卡列表可用顶栏 / 列表头的面板图标一键隐藏为 34px 细轨（带数量徽标，点击即展开）</dd>'
    + '<dt>应用 / Web 工作台（v3.13 · 对齐网卡 + FatbeansCreater）</dt><dd>与网卡同一套「左侧分类导航 + 过滤表达式 + 分页 + 底部详情」结构：应用分组 = 请求分类（全部请求 / HTTP / HTTPS / WebSocket / 已拦截 / 已修改）· 应用会话（全部应用 / 运行中 / 其他应用）· 统计分析（按应用 / 按域名 / 按处理结果 / 按协议）· 拦截改写队列；Web 分组 = 请求分类（全部 / HTTP/1.1 / HTTP/2 / WebSocket / 隧道 / 已拦截）· 域名会话（全部 / 已解密 / 隧道）· 统计分析 · 断点改写队列；过滤表达式（method == POST · host contains X · status == blocked · pid == 7312 · len >= 1000 · && 组合）+ 快捷 chips（GET / POST / HTTPS / WS / 已拦截 / 已修改；Web 为 HTTP/1.1 / HTTP/2 / WS / 隧道 / 已拦截）；应用请求表列：序号 / 时间 / 进程（图标 + 名称）/ PID / 方法（彩色标签）/ 协议 / 访问地址（主机加粗 + 路径弱化）/ 状态 / 大小 / 备注（归属质量在请求详情与「按应用」视图展示）；Web 请求表列：序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注；两表列宽按 1600 视口收窄，默认不出现横向滚动；底部请求详情面板（请求行 / 进程归属 / 访问地址字段树 + 摘要，可收起）；生效筛选以 chip 显示在底部列表筛选条（点击即清空）</dd>'
    + '<dt>系统进程选择（v3.13 · 获取系统进程）</dt><dd>应用页主工具栏「获取进程」/ 左侧应用列表「＋」打开系统进程对话框：顶部显示进程总数 / 运行中数量 / 更新时间 +「重新获取」；搜索（进程名 / PID / 路径 / 用户）+ 分组 chips（全部 / 桌面应用 / 后台进程 / 系统服务 / 已选）+ 全选当前 / 全选全部 / 清空；列表按类别分组，行内展示图标 / 名称 / 运行中标签 / 可执行文件路径 / PID / 用户 / 内存；点击行即多选，底部回显已选进程并「开始定向抓包（N）」</dd>'
    + '<dt>通道工具目录（v3.6）</dt><dd>三通道各一套六分组面板，同一分组标签下内容按通道专业化：网卡 23 项参考 Wireshark / easytshark（协议分层、端点统计、会话与流、名称解析、专家信息、吞吐与 IO、协议分布、追踪流、编辑封包、去重标注、构造发送、批量重放、网卡与过滤器、地址地理库、证书解密、存储导出、解码器、pcap 文件与 tshark 命令行、Lua 插件）；应用 25 项参考 FatbeansCreater（应用与进程、列表过滤、应用流量、取值器、封包比对、时序耗时、拦截器/修改器/回复器/重定向、封包发送、HTTP 发送器、发送方案、转发器、二级代理、WebHook、AI-MCP、API 与中控、编解码插件、打包与授权）；Web 23 项参考 Reqable + Fatbeans（会话分类、过滤器、WS/SSE 流、时间线瀑布、状态耗时、请求比对、取值器、断点、重写规则、Mock 回复、重定向、HTTP 发送/API 测试、集合与环境、Mock 服务器、上游与代理、证书与 HTTPS、转发器、HAR/curl 导入导出、代码生成）。新面板只写描述符（intro/列/行/动作），不复制 HTML</dd>'
    + '<dt>主工具栏（v3.13）</dt><dd>网卡：开始抓包 / 停止抓包（采集时蓝底主按钮）/ 分析文件 / 保存 / 捕获过滤… / HTTP 断点；应用：获取进程 / 启动 / 停止 / 挂机 / 重开 / 清空 / HTTP 断点；Web：代理监听 / 启动 / 停止 / 挂机 / 重开 / 清空 / 断点；右侧固定六组面板菜单；去掉重复计数与快捷工具堆叠，均只作用于当前通道，历史会话只读时禁用</dd>'
    + '<dt>过滤与分类（v3.13）</dt><dd>三页统一在列表上方放过滤表达式条（输入 + 查找 + 清空 + 快捷 chips + 命中计数 + 批量解码 / 工具入口），不再叠全局快捷筛选行；左侧分类导航与过滤表达式共同决定显示（只改显示不改序号、不丢包）；应用 / Web 有生效筛选时在底部显示列表筛选条（chip 点击移除 + 清空 + 已选中字节）</dd>'
    + '<dt>左侧选择列表（v3.13）</dt><dd>网卡 / 应用列表：标题 + 数量 + 操作图标（应用为获取进程＋ / 刷新 / 隐藏，网卡为刷新 / 隐藏）；网卡多选（至少保留 1 张、主选 = 最后选中、抓包中热增删）；应用搜索 / 已选置顶 / PID 与路径副行；隐藏后收成 34px 细轨（展开图标 + 数量徽标）</dd>'
    + '<dt>右侧功能坞</dt><dd>顶部一排带图标的页签（当前通道全部面板，窄时横向滑动）+ 标题（面板名 + 分组）+ 内容 + 页脚（序号 / 总数 · 通道 · 协议族 · 采集状态）；三页统一为可收起抽屉，默认收起，点过滤条「工具」或面板菜单展开，可点 × 收起</dd>'
    + '<dt>三通道隔离</dt><dd>网卡（接口 + 驱动级 BPF）/ 应用（进程 PID 定向 + 归属诊断）/ Web（本地代理 + HTTPS 解密）；各自独立持有包集合、采集开关、筛选、当前会话——切换只换视图，不停止也不清空其他通道；状态栏常显三条通道的采集态</dd>'
    + '<dt>协议自适应工具箱</dt><dd>「通用」+ 10 协议族（链路/ARP · IP/ICMP · TCP/UDP · DNS · TLS · HTTP · WebSocket · QUIC · RPC · 自定义）；工具本机执行、零网络，输出只读</dd>'
    + '<dt>会话管理</dt><dd>会话绑定通道（列表含通道列与各通道会话数 / 采集态）；名称即改即生效；切换会话即切换通道；导出 / 删除 / 新建 / 导入；通道当前会话禁用删除；历史会话只读</dd>'
    + '<dt>配置中心</dt><dd>左页签 8 组：捕获与解析（含默认抓包通道 / 默认混杂 / 捕获数量）· 代理与上游 · 本地服务 · 存储与导出 · 隐私与安全 · 外观与交互 · 快捷键 · 关于；脏标记 + 保存 / 恢复默认</dd>'
    + '<dt>状态栏</dt><dd>网卡页（easytshark）：抓包中 / 已停止 · 数据包总数 · 总字节数 · 显示 · 网卡 · 服务开关；应用 / Web 页（Fatbeans）：当前配置 · 已捕获 / 已显示 / 已拦截 / 已修改 / 已发送 · 已选中字节 · 服务开关（点击即启停并提示影响）</dd>'
    + '<dt>移动端</dt><dd>工具页只读子集（W5）+ 会话/配置入口 + 协议分层入口；配置页签横向滚动；面板以全屏 sheet 打开</dd>'
    + '<dt>微信与小程序工作台（v3.9 · §32）</dt><dd>左侧导航「专项」下新增独立页面（四页签：流量 / 小程序包 / 源码 / 关联），不是第四条抓包通道；合规门控（未授权只显示授权页）+ 环境条（版本 / 角色 / 能力 / 授权 / 预设抓包 / 刷新 / 存储）；流量页含解码侧栏（MMTLS 仅元数据、无解密按钮），源码页含文件树 + 只读代码查看 + 清单 / 风险 + 跨版本对比，包页支持 V1MMWX 行内 appid 校验、解包进度 / 取消与手动画像（字段级校验）；存储面板含用量 / 逐包删除二次确认 / 清空缓存 / 保留策略</dd>'
    + '<dt>工程结构</dt><dd>入口薄壳 HTML + css/ 8 个 + js/ 29 个（data 9 / core 11 / panels 3 / components 2 / pages 4）；零依赖零构建，顺序加载，file:// 可直接打开</dd>'
    + '</dl></div>'
    + '<div class="sp-group"><h4>断点与布局</h4><p>' + esc(m.breakpoint) + '</p></div>'
    + '<div class="sp-group"><h4>上下文菜单与字节查看（v2.9）</h4><dl class="sp-kv">'
    + '<dt>菜单触发</dt><dd>' + esc(CTX[p].trigger) + '</dd>'
    + '<dt>菜单外观</dt><dd>' + esc(CTX[p].menu) + '</dd>'
    + '<dt>字节视图</dt><dd>' + esc(CTX[p].bin) + '</dd>'
    + '<dt>交互</dt><dd>' + (META[p].desktop ? '右键包行 / Shift+F10 / ⋯ → 菜单；Ctrl+Shift+B 打开字节视图；点击字节或字符（Shift+点击扩选）→ 右键选区菜单' : '长按包卡片 500 ms → 动作表；详情抽屉「查看二进制与文本」；点击字节/字符选中，「选区操作 ⋯」弹选区菜单') + '</dd>'
    + '</dl></div>'
    + '<div class="sp-foot">原型内联令牌是 <code>design/tokens/platform-tokens.json</code> 的展示副本；正式 UI 由令牌生成各端主题（§23.6）。本原型仅作 UI 评审参考，不进入发布产物。</div>';
}
