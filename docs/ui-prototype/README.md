---
layer: ui-demo
role: UI 演示层入口（视觉与交互演示；不是实现依据）
normative: false
is_implementation_source: false
version: 3.26
read_for_implementation: docs/ui-spec/README.md
changelog: docs/ui-spec/changelog.md
---

# NetLens 跨端 UI 参考原型（UI 演示层 · v3.26）

> **这是 UI 层：只回答「长什么样、点起来什么感觉」。**
> **实现客户端 UI 前请读描述层入口 → [`docs/ui-spec/README.md`](../ui-spec/README.md)**（页面 / 面板 / 动作 / 字段契约 + 反误判对照）。
> 本目录所有 JS 都是浏览器演示代码：全局 `state`、`SEED_PACKETS`、`setInterval`、`localStorage`、`toast()` 都是**模拟**，不是客户端实现要求。

## 打开方式

| 方式 | 操作 |
|---|---|
| 直接打开 | 双击 `netlens-ui-platforms.html`（零依赖、零构建，支持 `file://`） |
| 本地静态服务 | 在 `docs/ui-prototype/` 下 `python -m http.server 8000`，访问 `http://127.0.0.1:8000/netlens-ui-platforms.html` |
| 评审深链 | `?platform=windows\|linux\|macos\|android\|ios\|harmonyos`、`?page=workspace\|apps\|web\|diag\|wechat\|tools`、`?theme=light\|dark\|system`、`?accent=blue\|indigo\|teal\|amber\|rose\|violet`、`?panel=<面板 id>`（桌面 `dialog` 面板直达弹窗）、`?dialog=capture\|proxy\|upstream\|about\|sessions\|config\|nic`、`?cfg=<配置页签>`、`?wx=flow\|packages\|source\|links&pkg=<id>&file=<path>`、`?view=bin`、`?menu=1` |

示例：`netlens-ui-platforms.html?platform=windows&page=apps&panel=http`（应用页 + HTTP 发送器面板）、`?page=wechat&wx=source`、`?platform=android&page=tools`。

## 目录（全部是 UI 演示代码）

| 路径 | 内容 | 说明 |
|---|---|---|
| `netlens-ui-platforms.html` | 入口薄壳 | 只做 `<link>` / `<script>` 顺序加载 + 外壳栏骨架 |
| `css/`（8 个） | 样式 | 令牌展示变量 + 六端风格 + 布局 / 组件 / 对话框 / 移动 / 查看器 / 抓包 / 微信 |
| `js/data/` | 演示数据与平台元信息 | `packets`（演示包生成，含服务端回程包）、`capture`（通道定义）、`panel-data`（`PANEL_DEFS` 63 面板 + 承载面名单 `PANEL_SURFACE_DIALOG` + 相关面板表 `PANEL_RELATED` + 规则 / 发送 / 配置演示值）、`wechat`、`protocols`、`tcp-seq`（TCP 序列表模拟：相对序号 / 重传 / 乱序 / 零窗口）、`shortcuts`、`tokens`（令牌副本）、`platforms`（`META`）、`nic-analysis` / `txn-analysis` |
| `js/core/` | 状态与交互骨架 | `state`、`actions`（`data-act` 分发）、`events`（事件委托 / 键盘）、`navigation`、`helpers`（过滤 / 导出纯函数 + 面板内容件 `kpiRow` / `dpCols` / `dpItem` / `dpFilter` / `dpEmpty`）、`capture-engine`（模拟抓包）、`render`（全量重绘 / Toast）、`ui-kit`（图标 / 令牌）、`context-menu`、`bin-viewer`、`packet-bytes` |
| `js/panels/` | 面板体（右侧功能坞与面板弹窗共用） | `panel-renderers`（含 v3.24 的 5 个内容型弹窗：追踪流 / 编辑封包 / 批量重放 / Mock 服务器 / 代码生成；v3.25 取值器 / 解码器改为左清单 + 右主体，其余专用面板补指标条；v3.26 双栏左清单加过滤、空状态、HTTP 实时校验）、`protocol-panels`、`spec-panels`（声明式面板 + 指标条 `kpis` + 操作 `acts`） |
| `js/components/` | 工作台骨架与对话框 | `workspace-chrome`（功能坞 / 工具栏 / 命令面板）、`dialogs`（9 个固定对话框 + 改键弹窗 + 面板弹窗） |
| `js/pages/` | 页面 | `desktop`、`mobile`、`wechat`、`spec`（右侧「设计规范」演示面板） |
| `tests/`（8 个） | 原型自检 | 见下 |

## 自检（修改原型后必须跑）

在本目录下：

```bash
node --check js/core/actions.js        # 语法检查（改动哪个 js 就 check 哪个）
node tests/buttons.check.js            # 每个 data-act 都有处理器 + 快捷键改键 / 筛选 / 导出行为
node tests/channels.check.js           # 三通道隔离、动态抓包模拟、过滤 / 统计口径
node tests/toolbox.check.js            # 协议自适应工具箱
node tests/wechat.check.js             # 微信与小程序工作台（门控 / 页签 / 解码 / 对比 / 存储）
node tests/contrast.check.js           # 令牌副本与 design/tokens 一致 + 对比度 AA
node tests/seq.check.js                # TCP 序列表模拟（确定性 / 标记规则 / 渲染）+ 演示控制条引擎行为
node tests/surface.check.js            # 面板承载面分流（dock / dialog、弹窗互斥与逐层关闭、工具菜单徽标）
node tests/content.check.js            # 面板内容（指标卡 / 双栏 / 5 个内容型弹窗 + 取值器 / 解码器双栏 / 全量 63 面板指标条 / 过滤 + 空状态 + 相关面板 + 放大 + HTTP 校验）
```

描述层（`docs/ui-spec/`）由仓库根的 `node tools/ui-spec.js` 从本目录**自动抽取**生成；改动了 `data-act` / `data-field` / `PANEL_DEFS` / 对话框 / 页面后要重跑它并 `node tools/ui-spec.js --check`。

## 面板易用性（v3.26，非产品 UI）

让面板「找得到、筛得动、点得顺」（规范 §26.3.2 易用性增强）：

- **双栏清单过滤**：`values` 取值器 / `decoder` 解码器 / `follow` 追踪流 / `codegen` 代码生成 / `replay` 批量重放 的左清单顶部加过滤框（`dpFilter(pid, ph)`，`data-role="dp-filter"` 实时写 `state.dpQuery[pid]`，`Esc` 清空，重渲染经 `data-focus` 保持焦点）；`dp-count` 在有过滤词时显示「匹配 / 总数」；无命中给空状态 +「清除过滤」（`panel-filter-clear`）；`value-add` 自动清掉 `values` 过滤词。
- **统一空状态**：`dpEmpty(icon, title, hint, action)` / `.dp-empty`——取值器无取值项（添加表达式）、过滤无命中（清除过滤）、追踪流无包（开始抓包）、代码生成无请求（去 Web 抓包）、拦截队列为空、发送器方案为空、端点统计无该类型、专家信息无该级别，都不再留空白或单句灰字。
- **放大到弹窗**：功能坞标题栏加「放大到弹窗」按钮（`panel-expand`，`expand` 图标），把当前轻量面板以模态弹窗打开（同一 `renderPanelBody`，更宽）；弹窗标识区分「功能坞面板 · 放大查看」/「复杂面板 · 弹窗」，关闭后回到原功能坞面板。
- **相关面板**：面板底部 `.dp-related` 行（`PANEL_RELATED` + `relatedPanels(id)`，每面板 2–3 个候选，按当前通道可见性裁剪、去自身；桌面走 `panel` 分流，移动端只列 `mobile` 面板并走 `mobile-panel`）。
- **HTTP 发送器实时校验**：`panelHttp` 复用 `parseHttpInputs` 渲染 `data-role="http-check"` 校验行（✓ 通过显示方法 / URL / 次数 / 间隔；⚠ 非法显示原因并禁用 `http-send`）。
- **键盘与细节**：双栏清单项焦点下 `↑` / `↓` 切换并选中；长表格表头在功能坞 / 面板弹窗内吸顶（`position: sticky`）；`.send-status.ok` 通过色。
- 自检见 `tests/content.check.js` 第 13 节；描述层同步见 `docs/ui-spec/global.md` §7「面板内容件」。

## 面板内容补全（v3.25，非产品 UI）

把「先给指标、再给主体、最后给动作」的层次补到其余专用渲染面板（规范 §26.3.2）：

- **全量指标条**：三通道 63 个面板（网卡 23 / 应用 25 / Web 23 个可见）标题下都有 2–4 个 `kpiRow` 指标卡，数值全部从当前数据算出：详情（长度 / 方向 / 归属 / 状态）、封包（长度 / 方向 / 归属）、数据流量（包 / 总字节 / 峰值桶 / 平均包长）、规则四件（规则 / 启用 / 停用，拦截器加「待决」队列数）、发送器（方案包 / 循环 / 已发 / 失败）、HTTP 发送器（方法 / 目标 / 次数 / 间隔）、取值器（当前结果 / 类型 / 来源 / 清单）、封包比对（未运行：左侧 / 右侧字节 + 待比对；运行后：差异 / 相同 / 行 / 显示）、工具箱（当前协议 / 协议族 / 协议工具 / 当前组）、日志（显示 / 总计 / 警告 / 错误）、网卡（网卡 / 在线 / 当前 / 快照）、协议分层（协议 / 包 / 字节 / 应用层）、端点（端点 / 远端 / 本机 / 总字节）、专家（条目 / 错误 / 警告 / 提示）、AI-MCP / 本地 API / WebHook / 转发器（服务 / 端口 / 端点 / 接管域 / 并发 / 队列 / 丢弃）。
- **双栏扩展**：`values` 取值器（左清单 6 个取值项 `value-pick`，右主体当前结果 / 类型 / 来源 + 来源卡 + 重新求值 / 删除 / 复制）、`decoder` 解码器（左清单 8 个解码器 `decoder-pick`，右主体当前 / 类型 / 版本 / 类别 + 说明卡 + 测试区）；连同 v3.24 的 5 个共 7 个弹窗面板用 `dpCols`。
- **内容件与修复**：新增 `.dp-card`（来源 / 说明卡）；`decoder-run` 的方向取自按钮 `data-dir`（原先恒用 `DEC_TEST.dir`，导致「编码」按钮与解码等效）；弹窗内「复制 / 导出面板文本」优先取 `.panel-dlg-body`（原先回落到底下的功能坞）；深链 `?panel=<dock 面板>` 会展开右侧功能坞。
- 数据与状态：`state.js` 新增 `valueSel`（取值器选中项），动作 `value-pick`（`actions.js`）；自检见 `tests/content.check.js` 第 10–12 节。

## 面板内容增强（v3.24，非产品 UI）

内容少的「声明式面板」在标题下补指标与操作；内容多的弹窗面板改成「左清单 + 右主体」，让大弹窗真的装得下内容（规范 §26.3.2）：

- **内容件**（`js/core/helpers.js` + `css/components.css`）：`kpiRow`（顶部指标卡行，窄坞 2 列 / 弹窗铺满）、`dpCols`（左清单 + 右主体双栏，≤720 px 叠单列）、`dpItem`（清单项按钮，选中态 `.on`）、`.code-block`（等宽代码块）、`.edit-table` / `.chk-val`（字段校验）。
- **声明式面板**（`js/panels/spec-panels.js`）：27 个 `PANEL_SPECS` 面板全部补 `kpis`（2–4 个可从表格数据算出的数字）与 `acts`（跳关联面板 / 复制表格 / 导出 / 打开对话框）。
- **5 个弹窗面板**（`js/panels/panel-renderers.js` 的 `PANEL_BODY`）：
  - `follow` 追踪流：左选多包流、右看重组消息（方向 / 时间 / 字节 / 载荷，未解出明文只显示元数据）+ 流级指标 + 复制重组文本；
  - `codegen` 代码生成：左选来源请求、右按 curl / Python / JavaScript / Go 页签生成代码块，可复制 / 去发送；
  - `editpkt` 编辑封包：TTL / Window / Payload 走 `data-field="edit.*"`，输入即校验，校验失败禁用发送且不发送；
  - `replay` 批量重放：左选方案、右看参数与包清单，可开始 / 停止（进度条 + 状态行）；
  - `mockserver` Mock 服务器：服务开关 + 端口 + 规则表（启用 / 停用 / 新增 / 删除 / 命中计数）。
- 数据与状态：`panel-data.js` 的 `REPLAY_SCHEMES` / `MOCK_CFG` / `MOCK_RULES` / `EDIT_CFG`，`state.js` 的 `followFlow` / `codegenLang` / `codegenSeq` / `replaySel` / `replayRun`；自检见 `tests/content.check.js`。
- 客户端落点与反误判见 `docs/ui-spec/global.md` §7「面板内容件」、`docs/ui-spec/README.md` 红线第 9 条与规范 §26.3.2。

## 面板承载面（v3.23，非产品 UI）

内容少的面板留右侧功能坞，内容多且复杂的用模态弹窗，便于查看与修改（规范 §26.3.1）：

- **分类**：`js/data/panel-data.js` 的 `PANEL_SURFACE_DIALOG` 列出 29 个复杂面板（`surface: 'dialog'`），其余 34 个为功能坞面板（`surface: 'dock'`）；全部 63 个面板的承载面见 `docs/ui-spec/panels.md`「承载面」列。
- **统一分流**：`openPanel(id)` 在桌面平台把 `dialog` 面板写入 `state.panelDialog` 并以模态弹窗打开（不进右侧功能坞），其余进右侧功能坞；工具二级菜单对复杂面板标「弹窗」徽标（`.pm-tag`），命令面板 `panel:<id>`、右键改包 / 追踪流、快捷键 `flow.follow` 与深链 `?panel=<id>` 都走同一入口。
- **功能坞页签**只列轻量面板（`dockPanels()`）；`dockPanel` 指向复杂面板时回落 `detail`。
- **弹窗**：`renderPanelDialog()` 复用 `renderPanelBody(id)`（没有第二套内容），标题栏带面板名 / 分组 /「复杂面板 · 弹窗」小标 / 关闭，脚注提示 Esc · 遮罩 · 关闭返回原右侧面板；与 `state.dialog` 互斥，Esc / `dialog-close` 逐层关闭。
- **移动端**没有右侧功能坞与弹窗：一律从工具页以底部全屏 Sheet 打开；质量自检见 `tests/surface.check.js`。
- 客户端落点与反误判见 `docs/ui-spec/global.md` §7「面板弹窗」、`docs/ui-spec/prototype-vs-src.md` `MOCK-12` 与规范 §26.3.1（`WorkspacePanelPlacement`）。

## 浏览器里直接模拟（v3.22，非产品 UI）

- **演示控制条**：入口 HTML 在 `shell-bar` 下方多一条「演示控制 · 非产品 UI」（`sim-toggle` 暂停 / 继续模拟、`sim-step` 单步一轮、`sim-speed` 倍速 1× / 2× / 4× / 0.5×、`sim-reset` 重置会话为初始快照 `SESSION_BASE`），右侧显示当前通道 · 采集态 · 出包间隔 · 本轮新增包数 / 字节 · BPF 过滤数。它只调 `capture-engine.js` 的演示定时器与内存快照，不改任何契约；**客户端没有这些控件**（`docs/ui-spec/prototype-vs-src.md` `MOCK-11`）。
- **TCP 序列表**：选中任意 TCP 包后，包详情（`renderDetailPanel`）、右坞面板、移动端详情抽屉都会附带序列表；网卡底部面板右侧可在「字节 | 序列表」间切换（`nic-inspect-pane`）；协议树 TCP 分支显示相对序号 / 确认号 / 标志 / 窗口 / 载荷 / 序列标记。数值来自纯函数 `js/data/tcp-seq.js` 的确定性模拟（每方向首包为 0，重传 / 乱序 / 零窗口按 FNV-1a 哈希规则生成），**不是真实 TCP 重组结果**。
- 双击 HTML 即可用（`file://`），无需服务器；`node tests/seq.check.js` 覆盖这些行为。

## 与另外两层的关系

| 层 | 路径 | 用途 | 实现时能否照搬 |
|---|---|---|---|
| UI 演示层（本目录） | `docs/ui-prototype/` | 看视觉、复现交互、评审深链 | **不能**（模拟逻辑禁止照搬；只可复用文案、顺序、面板名、表列、快捷键默认键位、令牌值） |
| 描述层（契约） | `docs/ui-spec/` | 页面 / 面板 / `data-act` / `data-field` 清单 + `prototype-vs-src.md` 反误判 | 实现前先读 |
| 客户端实现 | `src/NetLens.UI/` | Avalonia 客户端（手写控件树 + ViewModel） | 实现落点 |
| 规范正文 | `docs/UI设计与交互规范-v3.8.md` | 规则、不变量、事件码、验收 | 冲突时以它为准 |

## 维护约定（摘要，完整见《编程与架构规范》§19.1）

- 零依赖、零构建：不引入 npm 包 / 打包器 / 框架；`<script>` 按 `data → core → panels → components → pages → core/render` 顺序加载，共享全局作用域。
- 数据层纯函数放 `js/data/*.js`（不读写 `state`）；视图状态放 `js/core/state.js`。
- 交互统一 `data-act` 委托 + 全量重渲染；新增动作必须同时改 `js/core/actions.js` 的 `switch` 与自检。
- 通道差异通过 `CHANNELS` / `PAGE_CHANNEL` 与 `state.captureMode` 表达，不在页面里散落 `if (page === 'apps')`。
- 禁止在原型里写真实抓包 / 网络请求 / 文件写入；所有数据都是演示值。
- 版本变更记录见 [`docs/ui-spec/changelog.md`](../ui-spec/changelog.md)（v3.10–v3.26）。
