<!-- 迁移自 docs/ui-prototype/netlens-ui-platforms.html 头注释（UI 演示层 v3.21 起）；HTML 只保留短头 -->
---
layer: description
role: 原型 UI 变更记录（只记录 docs/ui-prototype 的版本变化）
normative: false
---

# 原型 UI 变更记录（changelog）

> **范围**：`docs/ui-prototype`（UI 演示层）的版本变化，v3.26 → v3.10 + 工程约定。
> **不在这里**：客户端 UI（`src/NetLens.UI`）与规范条款变化 → 见《UI 设计与交互规范-v3.8.md》的版本记录；文档地图版本见《架构设计-v2-内核模块服务应用UI.md》。
> **当前原型版本**：v3.26（入口 `docs/ui-prototype/netlens-ui-platforms.html`）。
> **用法**：查「某版原型改了什么 / 哪个版本引入了某个面板或行为」时读本文件；实现客户端请读 `README.md` 指向的契约文件。

## v3.26

面板易用性（双栏清单过滤 · 统一空状态 · 功能坞面板放大到弹窗 · 相关面板快捷跳转 · HTTP 表单实时校验 · 清单键盘导航）——① **清单过滤**：`js/core/helpers.js` 新增 `dpQueryOf(pid)` / `dpFilterHit(pid, text)` / `dpCountText(pid, shown, total)` / `dpFilter(pid, ph)`，`state.dpQuery` 按面板 id 存过滤词（不跨刷新）；`dpFilter` 渲染 `<input data-role="dp-filter" data-panel="<pid>" data-focus="dpq-<pid>">`（实时过滤、重渲染后经 `data-focus` 恢复焦点与光标，`Esc` 清空、IME 组合期间不重渲染）；5 个双栏面板左清单全部接入：取值器 `values`（名称 / 种类 / 类型 / 结果）、解码器 `decoder`（名称 / 类型 / 版本 / 描述）、追踪流 `follow`（域名 / IP / 协议）、代码生成 `codegen`（方法 / URL / 序号）、批量重放 `replay`（方案名 / 循环方式；保留原下标作 `data-value`，另补 `data-scroll="replaylist"`）；`dp-count` 在有过滤词时显示「匹配 / 总数」；`value-add` 自动清掉 `values` 过滤词保证新项可见。② **统一空状态**：新增 `dpEmpty(icon, title, hint, action)` 与 `.dp-empty`（图标 + 标题 + 原因 + 可选主操作）；取值器（无取值项 → 添加表达式；过滤无命中 → 清除过滤 `panel-filter-clear`）、解码器 / 追踪流 / 代码生成 / 批量重放（过滤无命中）、追踪流（无包 → 开始抓包）、代码生成（无请求 → 去 Web 抓包）、拦截队列为空、发送器方案为空、端点统计无该类型、专家信息无该级别均改用空状态。③ **放大到弹窗**：功能坞标题栏新增「放大到弹窗」按钮 `panel-expand`（图标 `expand`）——把当前轻量面板以模态弹窗打开（复用同一 `renderPanelBody`），`dockPanel` 指向复杂面板时回落为详情；弹窗标识区分「功能坞面板 · 放大查看」/「复杂面板 · 弹窗」，脚注说明关闭后返回原功能坞面板。④ **相关面板**：`js/data/panel-data.js` 新增 `PANEL_RELATED`（63 个面板各 2–3 个同通道或三通道共用候选），`workspace-chrome.js` 新增 `relatedPanels(id)` 并在 `renderPanelBody` 末尾追加 `.dp-related` 行（按当前通道可见性裁剪、去自身；桌面走 `panel` 分流、移动端只列 `mobile` 面板并走 `mobile-panel`）。⑤ **HTTP 表单实时校验**：`panelHttp` 复用 `parseHttpInputs` 渲染 `data-role="http-check"` 校验行（通过 ✓ 显示方法 / URL / 次数 / 间隔；非法 ⚠ 显示原因），非法时禁用 `http-send`（与 `http-send` 处理器同一套规则与文案）。⑥ **键盘与样式**：双栏清单项焦点下 `↑` / `↓` 切换并选中（`render()` 重渲染后焦点跟随 `.dp-item.on`）；`css/components.css` 新增 `.dp-filter` / `.dp-empty` / `.dp-related` / `.dp-rel` / `.send-status.ok`，长表格表头在 `.dock-body` / `.panel-dlg-body` 内 `position: sticky` 吸顶，`.dock-head` 双图标按钮间距收紧。⑦ **自检与描述层**：`tests/content.check.js` 新增第 13 节（过滤框与计数、5 个面板过滤与无命中空态、清除过滤、空状态、`PANEL_RELATED` 有效性与三通道全量相关行、放大到弹窗与关闭回落、HTTP 合法 / 非法 / 越界校验）；`tests/surface.check.js` 的「页签不含复杂面板」断言收紧到页签行（相关面板快捷入口可指向弹窗面板）；`tools/ui-spec.js` 在 `panels-content` 域登记 `panel-expand` / `panel-filter-clear` 并更新域说明，生成物 231 动作 / 69 字段 / 63 面板；`global.md` §7 面板内容件补过滤框 / 空状态 / 相关面板 / 放大查看四行。

## v3.25

面板内容补全（其余专用渲染面板补指标条；取值器 / 解码器改为「左清单 + 右主体」）——① **全量指标条**：`js/panels/panel-renderers.js` 与 `js/panels/protocol-panels.js` 的专用渲染面板在标题下补 `kpiRow`，三通道 63 个面板（网卡 23 / 应用 25 / Web 23 个可见）全部有 2–4 个可从当前数据算出的指标：详情（长度 / 方向 / 归属 / 状态）、封包（长度 / 方向 / 归属）、数据流量（包 / 总字节 / 峰值桶 / 平均包长）、规则面板共用（规则 / 启用 / 停用，拦截器加「待决」队列数）、发送器（方案包 / 循环 / 已发 / 失败）、HTTP 发送器（方法 / 目标 host / 次数 / 间隔）、封包比对（未运行：左侧 / 右侧字节 + 待比对；运行后：差异 / 相同 / 行 / 显示）、工具箱（当前协议 / 协议族 / 协议工具 / 当前组）、日志（显示 / 总计 / 警告 / 错误）、网卡（网卡 / 在线 / 当前 / 快照）、协议分层（协议 / 包 / 字节 / 应用层）、端点（端点 / 远端 / 本机 / 总字节）、专家（条目 / 错误 / 警告 / 提示）、AI-MCP（服务 / 端口 / 协议）、本地 API（服务 / 端口 / 端点 / 仅回环）、WebHook（服务 / 接管域 / 回调）、转发器（服务 / 并发 / 队列 / 丢弃）；`editpkt` 补 目标包 / 字段 / 校验通过 / 状态。② **双栏扩展**：`values` 取值器改为 `dpCols`——左清单列出全部取值项（`value-pick`，主标题 + 种类 · 类型 · 结果），右主体展示选中项的 4 个指标（当前结果 / 类型 / 来源 / 清单）、来源卡（`.dp-card`）与 重新求值 `value-eval` / 删除 `value-del` / 复制面板文本；`decoder` 解码器改为 `dpCols`——左清单列出 8 个解码器（`decoder-pick`），右主体展示 当前 / 类型 / 版本 / 类别 指标、说明卡与测试区（`decTest.input` / `decoder-run`）；弹窗面板中 `dpCols` 的由 5 个增至 7 个（另 5 个：追踪流 / 编辑封包 / 批量重放 / Mock 服务器 / 代码生成）。③ **内容件**：`css/components.css` 新增 `.dp-card`（来源 / 说明卡：标题 + 等宽来源 + 口径说明）；`state.js` 新增 `valueSel`（取值器选中项，null = 清单第一项）。④ **修复**：`decoder-run` 的编解码方向取自按钮 `data-dir`（原先恒用 `DEC_TEST.dir`，导致「编码」按钮与解码等效）；`value-add` 新增后选中新项、`value-del` 删除选中项后回落清单第一项；弹窗内「复制 / 导出面板文本」优先取 `.panel-dlg-body`（原先回落到弹窗底下的功能坞）；深链 `?panel=<dock 面板>` 会展开右侧功能坞（原先只写 `dockPanel`，看不到面板）。⑤ **自检**：`tests/content.check.js` 新增第 10–12 节（全量 63 面板 2–4 个指标卡、各专用面板指标文案、比对前后指标切换、取值器 / 解码器双栏的选择 / 求值 / 新增 / 删除 / 编解码方向）。

## v3.24

面板内容增强（内容少的旧表补指标与操作，内容多的弹窗面板改为「左清单 + 右主体」）——① **通用内容件**：`js/core/helpers.js` 新增 `kpiRow(items)`（顶部指标卡行，`[标签, 值, 副标?]`，窄坞自动 2 列、弹窗铺满）、`dpCols(side, main)`（左清单 + 右主体双栏，≤720 px 叠成单列）、`dpItem(on, act, value, title, sub)`（清单项按钮，选中态 `.on`）；样式见 `css/components.css` 的 `.kpi-row` / `.kpi` / `.dp-cols` / `.dp-item` / `.dp-sub` / `.dp-count`。② **声明式面板**：`specPanel` 支持可选 `kpis` 并在标题下渲染指标条；27 个 `PANEL_SPECS` 面板全部补 `kpis`（2–4 个可从表格数据算出的数字）与 `acts`（去关联面板 / 复制表格 / 导出 / 打开对话框）。③ **5 个内容型弹窗改专用渲染**（从 `PANEL_SPECS` 移入 `PANEL_BODY`）：`follow` 追踪流（`followFlows` 取多包流、左选流右看重组消息：方向 / 时间 / 字节 / 载荷，`follow-copy` 复制重组文本；未解出明文的包显式标注只显示元数据）、`codegen` 代码生成（左选来源请求 `codegen-pick`、右 4 种语言页签 `codegen-lang`：curl / Python requests / JS fetch / Go net/http，`codegen-copy` 复制代码）、`editpkt` 编辑封包（TTL / Window / Payload 走 `data-field="edit.*"` 写回 `EDIT_CFG`，`editChecks()` 实时校验、失败禁用 `edit-send` 且不发送，`edit-reset` 恢复默认）、`replay` 批量重放（左选方案 `replay-pick`、右看参数与包清单，`replay-run` / `replay-stop` 带进度条与状态行）、`mockserver` Mock 服务器（服务开关 `mock-svc` + 端口 `mock.port` + 规则表：`mock-toggle` / `mock-add` / `mock-del` / 命中计数）。④ **数据与状态**：`js/data/panel-data.js` 新增 `REPLAY_SCHEMES` / `MOCK_CFG` / `MOCK_RULES` / `EDIT_CFG`，`FIELD_ROOTS` 增 `edit` / `mock`；`state.js` 新增 `followFlow` / `codegenLang` / `codegenSeq` / `replaySel` / `replayRun`。⑤ **自检与描述层**：新增 `tests/content.check.js`（60 条断言：内容件渲染与转义、spec 面板指标与操作、三通道全量面板可渲染、5 个弹窗的结构与动作）；`tools/ui-spec.js` 新增动作域 `panels-content`（前缀 `follow` / `codegen` / `replay` / `edit` / `mock`），生成物 225 动作 / 69 字段 / 63 面板；规范新增 §26.3.2「面板内容结构」。

## v3.23

面板承载面分流（内容少留右侧功能坞、内容多且复杂用弹窗，便于查看与修改）——① **分类**：`js/data/panel-data.js` 新增 `PANEL_SURFACE_DIALOG`（29 个面板 id），`PANEL_DEFS` 运行时每项挂 `surface: 'dialog' | 'dock'`，判定维度见规范 §26.3.1（多行文本 / 代码 / 请求体编辑或大段输出、内部多页签、列表 + 详细编辑 / 发送 / 测试复合、并排对照、单列表格需横向滚动）；63 面板 = 29 弹窗 + 34 功能坞（各通道功能坞页签：网卡 15 / 应用 13 / Web 10）。② **统一入口**：新增 `openPanel(id)`——桌面平台且 `surface === 'dialog'` 写入 `state.panelDialog` 以模态弹窗打开，否则进右侧功能坞（`state.dockPanel` + `state.dockOpen`）；`data-act="panel"`、命令面板 `panel:<id>`、`goto-panel`、深链 `?panel=<id>`、右键（改包 / 追踪流）与快捷键 `flow.follow` 全部经它分流；`goto-panel` 先清 `dialog` / `panelDialog`。③ **模态弹窗**：`state.panelDialog` 与 `state.dialog` 互斥，`components/dialogs.js` 新增 `renderPanelDialog()`——复用 `renderPanelBody(id)`（无第二套内容），标题栏带图标 / 面板名 / 分组标签 /「复杂面板 · 弹窗」小标 / 关闭，体内隐藏 `.dp-title`、滚动记忆 `data-scroll="paneldlg"`，脚注说明 Esc / 遮罩 / 关闭返回原右侧面板；`dialog-close` 与 Esc 逐层关闭（先 `dialog` / 改键窗，再 `panelDialog`），点遮罩关闭；任一弹窗打开时全局快捷键不触发（Esc 除外）。④ **功能坞与工具菜单**：功能坞页签只列轻量面板（`dockPanels()`），`dockPanel` 指向复杂面板或不可见时回落 `detail`；工具二级菜单对复杂面板显示「弹窗」徽标（`.pm-tag`）与 `title` 说明，当前激活（弹窗或功能坞）项高亮。⑤ **样式**：`css/dialogs.css` 新增 `.dlg.panel-dlg`（宽 `min(920px, calc(100% - 72px))`、最大高 `calc(100% - 48px)`、≤720 px 视口 `calc(100% - 24px)`）、`.panel-dlg-body`、`.dlg-kind`、`.panel-dlg-note`；`css/capture.css` 新增 `.pm-tag`。⑥ **移动端不受承载面影响**：`openPanel` 在非桌面平台只写 `dockPanel`，`mobile:true` 面板仍从工具页以底部全屏 Sheet（`mobilePanel`）打开。⑦ **自检与描述层**：新增 `tests/surface.check.js`（109 条断言：分类完整性、`openPanel` 分流、功能坞页签数、弹窗内容与关闭入口、与 `dialog` 互斥、逐层关闭、工具菜单徽标、动作与深链入口）；`tools/ui-spec.js` 抽取 `PANEL_SURFACE_DIALOG` → `manifest.json` 的 `panels[].surface` 与 `counts.dockPanels` / `counts.dialogPanels`、`panels.md` 新增「承载面」列与统计；描述层新增 `MOCK-12`、`global.md` §7「面板弹窗」、`screens.md` 各页功能坞 / 浮层 / 防误判、规范 §26.3.1。

## v3.22

浏览器直接模拟 + TCP 序列表模拟——① 演示控制条（外壳 `sim-bar`，标注「非产品 UI」）：暂停 / 继续模拟（同步 `state.capturing` 与 `CHANNELS[mode].capturing`）、单步一轮（`engineStep(true)` 在暂停态手动推进一轮、不改采集开关）、倍速 1× / 2× / 4× / 0.5× 循环（`engineSetSpeed`，`setInterval` 间隔 800 / 400 / 200 / 1600 ms 并重建定时器）、重置会话（`engineResetSession` 以 `SESSION_BASE` 克隆恢复当前会话并清模拟统计，历史只读会话拒绝）；右侧 `simStat` 实时显示通道 · 采集态 · 间隔 · 本轮新增包数 / 字节与 BPF 过滤数；② 补上缺失的 `restartCapture()`（主工具栏「重开」/ F7 / 配置中心「应用并重新开始」原先调用未定义函数），F6 停止同步本通道采集态；③ TCP 序列表模拟（`js/data/tcp-seq.js` 纯函数，不读写 state）：端点对归流（忽略客户端临时源端口）、每方向首包相对 Seq = 0、相对 Ack = 反方向连续收到的字节数；FNV-1a 哈希按「流 | 方向 | 位置 | 包序号」确定性产出重传（7%，复用上一段起始序号与长度）/ 乱序（7%，跳 64–256 字节）/ 零窗口（4%，窗口 0、下一个同方向包窗口更新 65535）；补缺口从连续游标交付并合并已在缓冲的乱序段，同一流重复计算一致、追加新包不改历史行；④ 序列表四个入口：包详情 `renderDetailPanel`、右坞 `panelDetail`、移动端详情抽屉、网卡底部面板右侧「字节 | 序列表」页签（`nicInspectPane` + `nic-inspect-pane`）；协议树 TCP 分支改用相对序号 / 确认号 / 标志 / 窗口 / 载荷 / 序列标记；工具箱「序列号分析」带入当前流相对 Seq 与摘要；⑤ 种子补 12 个服务端回程包（SSH / 明文 HTTP / TLS 各 4 个，含纯 ACK 行），网卡包 203 → 215、应用通道 99 → 111，序列表可演示双向 Ack 推进与入站乱序 / 重传；⑥ 新增 `tests/seq.check.js`：确定性 / 前缀稳定 / 各标记规则 / 汇总一致 / 渲染上限 / 控制条引擎行为（暂停单步、倍速循环、重置快照、重开、只读拦截）

## v3.21

对齐 src 最新 UI 代码——① 全局快捷键改键（UiShortcutMap / ConfigPage 快捷键卡片 / UiZoom）：配置中心「快捷键」页 8 条全局命令（会话导入 Ctrl+O / 会话导出 Ctrl+E / 页面刷新 F5 / 追踪流 Ctrl+Shift+F / 命令面板 Ctrl+K / 缩放 Ctrl+= · Ctrl+- · Ctrl+0）逐条可「改键 / 恢复默认」，改键弹窗按下新组合（Esc 取消、单独修饰键忽略、无修饰键字母数字拒绝、与其它命令重复拒绝并在原位提示），覆盖存 localStorage（重开恢复），改键立即生效且可实际触发动作，缩放按 6 档作用于整页；② Toast 浮条（MainWindow.OnNotified）：右下角堆叠最多 3 条、4 秒自动移除、四级配色（info / success / warning / error）；③ 发送器（ComposerPanel）：HTTP 发送器补「次数（1–1000）/ 间隔毫秒（0–600000）」与同文案校验、循环发送进度、停止（中止原因写状态行）、查看响应只读窗口（目标 / 状态 / 响应头 / 正文预览 + 复制全部）、清空；TCP 发送器方案补「导入… / 导出…」JSON 与次数 / 间隔校验；④ 面板样式补 `.sc-grid` / `.send-status` / `.resp-view` / `.rebind-dlg`，配置中心固定快捷键表同步移除已迁入全局表的 F5 / Ctrl+K；新增 `tests/buttons.check.js` 快捷键改键 / 持久化 / 冲突 / 发送器校验回归

## v3.20

动态抓包模拟——① 采集模板不再单列 8 条临时模板，直接复用 data 层流模板（网卡 `NIC_FLOW_TPL` 全量含 mDNS / DNS / ARP / ICMPv6 无主流、应用只取已勾选应用的流、Web 取 `WEB_FLOW_TPL`），新包与历史包是同一批流量；② 新包时间改为接在「已捕获最后一个包」之后递增 12–712 ms（原来取系统时钟，会出现新包时间早于历史包的倒流）；③ 采集速率按通道区分（网卡 1–3 包 / 轮、应用与 Web 1–2 包 / 轮）；④ 新包按概率产出 `blocked` / `modified`，拦截改写队列抓包时不再恒空；⑤ 默认 BPF 预设由「仅 HTTP」改为「全部流量」（原型打开即见动态流量），模板库补 2 条 80 端口明文 HTTP 流，切回「仅 HTTP」时仍有包可看且被筛掉的包计入状态栏统计

## v3.19

修复应用 / Web 工作台列表空数据——`CHANNELS[mode].filter` 与「清空筛选」构造的 filter 只有 dir / proto / method / status 四个键，v3.17 新增的 `filter.app` 判断写成 `f.app !== 'all'` 会把 `undefined` 当成「筛某个应用」，于是切到应用 / Web 通道后 `workPkts()` 把整片列表剔除（页面显示「共 0 条」，启动采集也看不到新包）；改为 `f.app && f.app !== 'all'`（缺键 = 不过滤），并在 `tests/channels.check.js` 增加回归断言：三通道默认筛选下可见条数 = 全量、按应用筛选只留该应用

## v3.18

演示数据扩量——① 网卡会话 12 → 203 包（生成器按 15 个流模板展开：浏览器 / 微信 / 钉钉 / Edge / VS Code / SSH / 更新服务 / OneDrive + mDNS / DNS / ARP / ICMPv6 无主流，序号 1048–1235 保序、尾部 3 条迟到包复用序号，覆盖 blocked / modified / sent 与 exact / high / inferred / unknown 四种归属）；② Web 会话 6 → 48 事务（HTTP/2 微信 · WebSocket 钉钉 · HTTP/1.1 明文 · TLS 1.3 CONNECT 隧道，7 个域名）；③ 应用通道随之 9 → 100 包（四类目标应用派生）；④ 微信工作台流量 7 → 15 条（只补 MMTLS / TLS / 未知，小程序仍 3 条，故「关联」分组不变）；⑤ 补齐偏空数据集：日志 9 → 24 行、规则库 7 → 12 条、拦截队列 2 → 5 条（后 3 条取自真实 blocked 包）、取值器 3 → 6 条、解码器 5 → 8 条、发送器 2 → 5 条；⑥ 专家信息改为从扩量包中挑选真实异常（拦截 / 改写 / 迟到 / SSH / NDP），ARP 条目包号不再指向不存在的包；⑦ channels / wechat 两个自检的硬编码数量改为按数据推导

## v3.17

占位按钮全部接线为真实动作——① 桌面标题栏：最小化收成标题条（「还原窗口」恢复）/ 最大化铺满舞台（再点还原）/ 关闭后舞台显示「已关闭」占位并可重新打开；Linux 主菜单与 macOS 搜索图标打开命令面板，macOS 分享导出当前过滤为 HAR（本地生成，仅元数据）；② 右键菜单：书签切换真实落回包对象（列表序号后 ★）、复制为 curl（复用工具箱生成器，授权头脱敏）、按应用 / 按协议筛选写入 filter（可再点取消）、追踪流打开「追踪流」面板、导出所选包为单条 HAR、备注与改包草案按通道打开字节视图 / 改包面板；③ 详情动作条：添加备注打开字节视图、改包草案打开改包面板；④ 移动端：顶栏搜索展开输入框按序号 / 协议 / URL / 应用过滤、iOS 分段「全部 / 已归属 / 未归属」真实筛选、Android · HarmonyOS「更多」弹出动作表、诊断导出为 JSON 下载；⑤ 协议分层「复制表格」与专家信息「导出」改为真实剪贴板 / 文本下载；⑥ 新增 tests/buttons.check.js：静态校验 200 个 data-act 均有处理器 + 应用 / 归属 / 搜索筛选与 HAR / 诊断快照行为

## v3.16

令牌对比度按 WCAG AA 校正（令牌源 v3.0 与原型副本同步）——① 亮色压深 muted 与主色（Linux #656E78 / #1C71D8、macOS #636368 / #0071E3、iOS #6B6B70 / #0062CC，macOS·iOS accentText 同步压深）；暗色保留高亮主色、accentFg 改深色（#08182E / #06182E / #00173D）；青碧预设亮色主色 #0F766E；② 新增 tests/contrast.check.js：副本与唯一来源逐键一致 + 六端 × 亮暗 6 组比值与 7 档预设全部 ≥ 4.5:1；③ 命令面板「最近使用」经 localStorage（netlens.cmdRecent.v1）跨刷新保留，存储不可用时静默降级为会话内

## v3.15

主题 / 强调色 / 可访问性 / 命令面板继续完善——① 主题三态：亮色 → 暗色 → 跟随系统（matchMedia prefers-color-scheme 监听，?theme=system 直达，外壳按钮 title 提示下一态）；② 强调色 7 档预设（平台默认 + 海洋蓝 / 靛蓝 / 青碧 / 琥珀 / 玫红 / 紫罗兰，亮暗各一套 accent / accentFg / accentSoft / accentText / selected，外壳色点一键切换，?accent=teal 直达）；③ 规范面板新增「对比度自检（WCAG AA）」：对当前令牌（含强调色预设与半透明叠加）实时计算 6 组前景 / 背景比值并给出 AA / 大字 / 不足徽标；④ 命令面板扩展到 47 项（常用动作 19 项：挂机 / 重开 / 清空 / 新建·保存·导出会话 / 列表显隐 / 批量解码 / 字节查看器 / 主题三态等），空查询时把最近执行的 5 条置顶为「最近使用」分组

## v3.14

视觉基准对齐现代开发者工具（Linear / Raycast / Vercel Geist / Proxyman 2025–2026 规范）——① 外壳去噪：画布改中性炭底 + 极弱单色顶光（去掉蓝紫双径向渐变），分段控件 / 主题按钮 / 规范面板改中性灰阶；修复外壳分段控件被窗口 .seg 覆盖成浅色并截断（Win… / mac…）的问题；② 窗口内层级：图标轨与主区同底退后、选中项主色浅底 + 左侧强调条、标签 10px，表头加字距，窗口内键盘焦点统一 2px 主色描边，纯图标按钮 aria-label + 当前页 aria-current；③ 交互反馈：弹窗 / 应用选择器 / 命令面板 / 工具菜单短促进入动效，支持 prefers-reduced-motion；表格空态改为图标 + 说明块；④ 新增命令面板（Ctrl/⌘+K 或顶栏搜索图标）：搜索跳转页面 / 打开面板 / 常用动作，↑↓ 选择 Enter 执行 Esc 关闭，输入焦点与选中项重渲染后保持

## v3.13

外壳与布局简洁化 + 应用抓包补齐进程选择——① 左侧导航收为 64 px 图标轨（图标 + 9.5 px 标签 + 通道采集点），旧「会话条 + 目标条 + 筛选栏 + 菜单栏」合并为单行 42 px 顶栏（会话 + 目标摘要 + 捕获过滤 / 代理设置 / 列表显示隐藏 / 配置图标），主工具栏只留当前通道最常用的采集动作 + 右侧六组面板菜单（弹层 position:fixed 不被工具栏裁剪）；② 网卡 / 应用左侧列表标题行与顶栏均带隐藏图标，隐藏后收成 34 px 细轨（展开图标 + 数量徽标），宽度让给表格；③ 应用页工具栏「获取进程」/ 列表「＋」打开系统进程对话框（19 个进程按桌面应用 / 后台进程 / 系统服务分组，搜索 + 分组 chips + 全选当前 / 全选全部 / 清空 + 多选 + 开始定向抓包）；④ 应用 / Web 工作台对齐网卡：左侧分类导航（请求分类 / 应用或域名会话 / 统计分析 / 拦截改写队列）+ 过滤表达式（method == POST · host contains X · status == blocked · pid == 7312 · len >= 1000 · && 组合）+ 快捷 chips + 分页条 + 底部请求详情 + 列表筛选条；请求表字段优化为应用 10 列（序号 / 时间 / 进程 / PID / 方法 / 协议 / 访问地址 / 状态 / 大小 / 备注）与 Web 10 列（序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注），列宽按 1600 视口收窄不横向滚动

## v3.12

整体视觉现代化 + 工作台布局按参考软件重排——网卡工作台对齐 easytshark（左侧分组导航：数据包 / 通信会话 / 进程分析 / 统计分析 + 过滤表达式与「查找」+ 数据包表 序号/时间/源 IP+归属地/源端口/目的 IP+归属地/目的端口/协议/长度/信息 + 分页条 + 底部协议解析树与 Hex/ASCII 字节面板 + 状态栏数据包总数/总字节数，右侧功能坞改可收起抽屉）；应用 / Web 工作台对齐 FatbeansCreater（主工具栏：配置/目标进程/启动/挂机/停止/重开/清空/断点 + 快捷工具，列表页签「封包列表 | 批量解码」，快捷筛选行，封包列表 序号/备注/时间/进程/协议/方法/访问地址/状态/数据长度/归属或加密，底部列表筛选条，功能坞顶部图标页签行）；外壳与组件（外壳栏 / 规范面板 / 工具栏 / 筛选 / 表格选中与异常行 / 滚动条）同步美化

## v3.11

所有面板在数据被遮挡时支持横向滑动——数据包 / 会话 / 统计 / 进程列表统一加粗滚动条，功能坞 / 弹窗 / 微信 / 移动端面板内表格按内容展开不挤压，工具条 / 会话条 / 状态栏 / 目标条 / 视图条超宽可滑；溢出面板支持按住拖动平移与滚轮转横向；修复拆分残留的 <style> 标签导致 *{box-sizing:border-box} 失效

## v3.10

网卡 / 应用目标条横向 chips 改为左侧列表（搜索 / 多选 / 已选置顶 / 隐藏列表）；抓包列表表头可拖拽调列宽（双击恢复默认），超宽时横向滚动

## 工程约定

- 工程结构：HTML 薄壳 + css/*.css（8 个）+ js/{core,data,panels,components,pages}/*.js（30 个；v3.21 新增 js/data/shortcuts.js）
- 零依赖、零构建：普通 <link>/<script> 顺序加载，支持 file:// 直接打开；复用靠共享函数（ui-kit/helpers/dialogs）
- 令牌唯一来源：design/tokens/platform-tokens.json（js/data/tokens.js 仅展示副本）
- 对应架构文档 §23（跨端）、§24（查看器）、§26（工作台）、§27（会话/配置）、§28（抓包形态）、§30（三通道隔离）、§32（微信与小程序工作台）
