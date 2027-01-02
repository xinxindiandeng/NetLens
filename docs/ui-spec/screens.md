---
layer: description
role: 页面契约（6 个界面：3 个抓包通道页 + 诊断 + 微信 + 移动端外壳）
normative: true
source_of_truth: docs/UI设计与交互规范-v3.8.md（§23 / §24 / §26–§29 / §32）
prototype: docs/ui-prototype/netlens-ui-platforms.html（UI 演示层，v3.26）
---

# 页面契约（`docs/ui-spec/screens.md`）

> 每个小节以 `SCR-*` 为稳定 ID，锚点 `<a id="scr-*"></a>` 可被直接链接。
> 「原型渲染函数」给出 `docs/ui-prototype/js/...` 的位置（**仅用于对照，不是实现来源**）；「客户端落点」给出 `src/NetLens.UI/` 的现状实现。
> 公共外壳（标题栏 / 图标轨 / 顶栏 / 工具栏 / 状态栏 / Toast / 对话框）见 `global.md`；面板清单见 `panels.md`；按钮动作见 `actions.md`。

## 总览

| ID | 页面 `page` | 标题 | 通道 | 形态 | 原型入口 | 客户端落点 |
|---|---|---|---|---|---|---|
| `SCR-WORKSPACE` | `workspace` | 抓包工作台（网卡通道） | `nic` | 桌面 | `?platform=windows&page=workspace` | `CapturePage.cs` + `PanelWorkbenchPage.cs` |
| `SCR-APPS` | `apps` | 应用抓包（应用通道） | `app` | 桌面 | `?platform=windows&page=apps` | `TxnWorkbenchPage.cs` + `AppPickerDialog.cs` |
| `SCR-WEB` | `web` | Web 抓包（Web 通道） | `web` | 桌面 | `?platform=windows&page=web` | `TxnWorkbenchPage.cs` |
| `SCR-DIAG` | `diag` | 归属诊断 | — | 桌面 | `?platform=windows&page=diag` | `DiagPage.cs` |
| `SCR-WECHAT` | `wechat` | 微信与小程序工作台 | —（专项，不是第四条通道） | 桌面 | `?platform=windows&page=wechat` | `WeChatPage.cs` |
| `SCR-MOBILE` | `workspace` / `apps` / `diag` / `tools` / `wechat` | 移动端外壳（Android / iOS / 鸿蒙） | 只读子集 | 移动 | `?platform=android` | 桌面宿主无对应（§23.1 / §23.5 / §29.7） |

> 三通道一页一条，`PAGE_CHANNEL = { workspace:'nic', apps:'app', web:'web' }`（`js/data/capture.js`）；进页面即切到该页通道，各通道的采集开关 / 会话 / 面板可见性各自保留（§29.2 / §29.3）。

---

<a id="scr-workspace"></a>
## `SCR-WORKSPACE` 抓包工作台（网卡通道）

| 项 | 值 |
|---|---|
| 通道 | `nic`（网卡，WinDivert NETWORK 层 / AF_PACKET / BPF，按平台见 `global.md` §2） |
| 原型入口 | `netlens-ui-platforms.html?platform=windows&page=workspace` |
| 客户端落点 | `src/NetLens.UI/CapturePage.cs`、`src/NetLens.UI/PanelWorkbenchPage.cs`、`src/NetLens.UI/CaptureViewModel.cs` |
| 规范锚点 | §26.2 主窗口信息架构 · §28.1 双模式抓包 · §29.2 通道模型 · §29.6 三通道数据面差异 |

### 区域（自外向内、自上而下）

| # | 区域 | 内容 | 原型渲染函数（`docs/ui-prototype/js/...`） | 客户端落点 |
|---|---|---|---|---|
| 1 | 窗口标题栏 | 应用标识、会话名、最小化 / 最大化 / 关闭（`win-min` / `win-max` / `win-close`，关闭后舞台显示「已关闭」占位 + `win-restore`） | `pages/desktop.js` `renderTitlebar` | `MainWindow.cs` / `ShellChrome.cs` |
| 2 | 左侧图标轨 | 抓包工作台 / 应用抓包 / Web 抓包（带采集点）；分隔线后 归属诊断 / 微信小程序（未授权 `!`、未启用 `关` 徽标）；底部 会话（数量徽标）/ 配置 | `pages/desktop.js` `renderSide` | `MainWindow.cs` / `ShellChrome.cs` |
| 3 | 顶栏 | ① 会话按钮（打开 `sessions` 对话框；历史会话带「只读」标签）② 目标摘要（已选网卡 / 混杂开关 / BPF / 实时速率）③ 右侧图标：捕获过滤（`open-dialog:nic`）、命令面板、左侧列表显隐（`toggle-picker`）、配置中心（`open-dialog:config`） | `pages/desktop.js` `renderTopBar` | `MainWindow.cs` / `CapturePage.cs` |
| 4 | 主工具栏（网卡） | 开始抓包（`capture-start`）/ 停止抓包（`capture-stop`）/ 分析文件（`panel:pcapfile`）/ 保存（`sess-save`）/ 捕获过滤…（`open-dialog:nic`）/ 断点（`breakpoint`，三态：关 → 仅 HTTP → 全部）/ 右侧六分组面板菜单（`pmenu` → `panel`，承载面 `dialog` 的复杂面板项带「弹窗」徽标，§26.3.1） | `components/workspace-chrome.js` `renderToolbar` | `CapturePage.cs` |
| 5 | 左侧选择列表 | 网卡搜索、多选、已选置顶；可折叠为 34 px 细轨（顶栏 / 列表头 `toggle-picker`） | `pages/desktop.js` `renderNicPicker` | `CapturePage.cs` |
| 6 | 工作区 · 分类导航 | 数据包（全部 / ARP / ICMP / ICMPv6）· 通信会话（TCP / UDP / DNS / HTTP / SSL-TLS / SSH）· 进程分析 · 统计分析（IP / 协议 / 国家）；`nic-nav`，带各分类条数 | `pages/desktop.js` `renderNicWs`、`data/nic-analysis.js` `NIC_NAV` | `CapturePage.cs` |
| 7 | 工作区 · 过滤表达式条 | 表达式输入（`data-role="nic-query"`）、查找（`nic-find`）、清空（`nic-query-clear`）、快捷 chips TCP / UDP / DNS / TLS / HTTP / ARP（`nic-query-chip`，点击写入表达式）、命中总数、工具按钮（`dock-open`） | `pages/desktop.js` `renderNicWs` | `CapturePage.cs` |
| 8 | 工作区 · 内容区 | 数据包表（12 列：序号 / 时间 / 源 IP / 源归属地 / 源端口 / 目的 IP / 目的归属地 / 目的端口 / 协议 / 长度 / 信息 / 操作）/ 会话表 / 统计表 / 进程表；列宽可拖拽（`data/…` 表头 `.col-resize`）；分页（每页 50 / 100 / 200）；底部协议解析树 + 右侧内容区两页签「字节（Hex/ASCII）| 序列表」（`nic-inspect-toggle` 显隐、`nic-inspect-pane` 切页签；序列表 `ui-kit.js` `tcpSeqTable` 给当前包所属 TCP 流的相对 Seq / Ack 与重传 / 乱序 / 窗口标记，非 TCP 包给空态） | `pages/desktop.js` `nicPacketTable` / `nicFlowTable` / `nicStatsTable` / `nicProcessTable` / `renderNicInspect` | `CapturePage.cs` |
| 9 | 右侧功能坞（抽屉） | 默认收起；`dock-open` 展开：页签行（`dockPanels()`，当前通道的**轻量**面板）+ 面板体 + 页脚（`序号 / 总数 · 通道 · 协议族 · 采集状态`）；`dock-close` 收起。内容多且复杂的 29 个面板不进页签，以模态弹窗打开（§26.3.1） | `components/workspace-chrome.js` `renderDock` | `PanelWorkbenchPage.cs` |
| 10 | 状态栏 | 采集灯 + 抓包中 / 已停止 + 捕获方式；数据包总数；总字节数；显示 N；网卡名；右侧服务开关 代理 / API / WebHook / MCP（`svc-toggle`） | `pages/desktop.js` `renderDesktop` | `MainWindow.cs` / `CapturePage.cs` |
| 11 | 浮层 | 命令面板（`Ctrl+K`）、对话框、**面板弹窗**（`panel-dlg`，承载面 `dialog` 的复杂面板，§26.3.1）、字节查看器、右键 / 长按上下文菜单 | `components/dialogs.js`、`components/workspace-chrome.js` `renderCmdk` | 见 `global.md` §5–§7 |

### 状态与门控

| 状态 | 触发 | 可见结果 |
|---|---|---|
| 采集中 / 已停止 | `capture-start` / `capture-stop` / `capture-pause` / `capture-restart` / `capture-clear` | 工具栏主按钮切换、状态栏采集灯亮灭、图标轨采集点、抓包列表陆续追加新包（原型由 `capture-engine.js` 模拟；客户端由真实采集服务驱动） |
| 历史会话只读 | 当前会话非 `active` | 顶栏「只读」标签；开始 / 停止 / 挂机 / 重开 / 清空禁用，提示「历史会话只读：请先新建会话」（§29.5） |
| 空会话 / 无包 | 0 包 | 列表空态提示；详情区「选择一条包查看详情」 |
| 过滤无命中 | 表达式筛掉全部 | 列表空态，但包总数 / 序号不变（过滤只影响显示） |
| 窗口最小化 / 最大化 / 关闭 | `win-min` / `win-max` / `win-close` | 最小化收成提示条 +「还原窗口」（采集继续）；最大化铺满舞台；关闭显示「已关闭」占位，数据保留 |

### 关键 `data-act`（全量见 `actions.md`）

`capture-start` `capture-stop` `capture-pause` `capture-restart` `capture-clear` `breakpoint` `sess-save` `open-dialog`（`nic` / `sessions` / `config` / `procs`）`panel` `pmenu` `dock-open` `dock-close` `nic-nav` `nic-find` `nic-query-chip` `nic-query-clear` `nic-inspect-toggle` `nic-inspect-pane` `nic-select` `nic-pick` `nic-flow-pick` `nic-flow-open` `nic-apply` `toggle-picker` `svc-toggle` `win-min` `win-max` `win-close` `win-restore`

### 防误判（实现前必看）

- 原型「开始抓包」只是 `state.capturing = true`，由 `js/core/capture-engine.js` 定时把演示包 push 进 `PACKETS`；客户端必须走 `ICaptureService` → `SessionService` 落库，UI 订阅包流（`MOCK-02` / `MOCK-03`）。
- 过滤表达式只影响**显示**，不改序号、不丢包（§29.3 不变量）；不要把过滤写回采集或存储。
- 表格「12 列」的列名 / 顺序以 `pages/desktop.js` `nicPacketTable` 的 `tableThead` 为准；列宽可拖拽、横向滚动按客户端布局实现，不要照搬原型 CSS px。
- **TCP 序列表是演示模拟**（`MOCK-11`）：相对序号 / 相对确认号 / 重传 / 乱序 / 零窗口由 `js/data/tcp-seq.js` 的哈希规则生成，不是真实序列号与重组判定；客户端取协议树解析的真实 seq / ack / win / flags 与 `TcpReassembler` 结果（§23 / §24.1）。
- **面板承载面**（§26.3.1）：内容少的面板留在右侧功能坞；内容多且复杂的（多页签、长文本 / 大段输出、列表 + 编辑 / 发送 / 测试复合、并排对照）以**模态弹窗**打开——原型统一由 `openPanel(id)` 按 `PANEL_BY_ID[id].surface` 分流（`state.panelDialog` 与 `state.dialog` 互斥，Esc / 遮罩 / 关闭逐层，`?panel=<id>` 深链直达弹窗；`MOCK-12`）；客户端用面板放置（`WorkspacePanelPlacement`）与对话框窗口 / 工具窗承载，不要照抄 `state.panelDialog` 写法。
- **面板内容件**（§26.3.2）：弹窗面板（追踪流 `follow` / 编辑封包 `editpkt` / 批量重放 `replay`）为「左清单 + 右主体」：左选流 / 方案 / 请求，右看重组消息 / 参数与包清单 / 字段校验；声明式轻量面板在标题下加 2–4 个指标卡（`kpi`）与操作入口（`acts`）。原型里的流重组文本、重放方案、`EDIT_CFG` 与 `setTimeout` 进度都是演示数据（`MOCK-01` / `MOCK-06`）；客户端用 `TcpReassembler`、真实发送服务与校验器，不要照抄常量。

---

<a id="scr-apps"></a>
## `SCR-APPS` 应用抓包（应用通道）

| 项 | 值 |
|---|---|
| 通道 | `app`（进程定向抓包：WinDivert FLOW/SOCKET 归属 / libproc / procfs 等，按平台见 `global.md` §2） |
| 原型入口 | `netlens-ui-platforms.html?platform=windows&page=apps` |
| 客户端落点 | `src/NetLens.UI/TxnWorkbenchPage.cs`、`src/NetLens.UI/AppPickerDialog.cs`、`src/NetLens.UI/PanelWorkbenchPage.cs` |
| 规范锚点 | §26.2 · §28.1 · §29.2 · §29.6 · §26.4（面板） |

### 区域

| # | 区域 | 内容 | 原型渲染函数 | 客户端落点 |
|---|---|---|---|---|
| 1 | 外壳 | 同 `SCR-WORKSPACE` 的标题栏 / 图标轨 / 顶栏 / 状态栏（应用通道状态栏：当前配置 · 抓包中 · 通道 · 已捕获 / 已显示 / 已拦截 / 已修改 / 已发送 / 已选中字节） | `pages/desktop.js` `renderDesktop` | `MainWindow.cs` |
| 2 | 主工具栏（应用） | 获取进程（`open-dialog:procs`）/ 启动（`capture-start`）/ 停止（`capture-stop`）/ 挂机（`capture-pause`）/ 重开（`capture-restart`）/ 清空（`capture-clear`）/ 断点（`breakpoint`）/ 六分组面板菜单 | `components/workspace-chrome.js` `renderToolbar` | `TxnWorkbenchPage.cs` |
| 3 | 左侧选择列表 | 已选目标应用列表（搜索 / 已选置顶 / 移除 `remove-app` / `+` 打开 `procs` 对话框）；可折叠（`toggle-picker`） | `pages/desktop.js` `renderAppPicker` | `TxnWorkbenchPage.cs` / `AppPickerDialog.cs` |
| 4 | 工作区 · 分类导航 | 请求分类（全部 / HTTP / HTTPS / WebSocket / 已拦截 / 已修改）· 应用会话（全部 / 运行中 / 其他）· 统计分析（按应用 / 域名 / 处理结果 / 协议）· 拦截改写；`txn-nav`，带条数 | `pages/desktop.js` `renderTxnWs`、`data/txn-analysis.js` `TXN_NAV.app` | `TxnWorkbenchPage.cs` |
| 5 | 工作区 · 过滤表达式条 | 输入（`data-role="txn-query"`）、查找（`txn-find`）、清空（`txn-query-clear`）、快捷 chips GET / POST / HTTPS / WS / 已拦截 / 已修改（`txn-query-chip`，写入表达式）、命中数、批量解码（`txn-batch`）、工具（`dock-open`） | `pages/desktop.js` `renderTxnWs` | `TxnWorkbenchPage.cs` |
| 6 | 工作区 · 内容区 | 请求列表（10 列：序号 / 时间 / 进程 / PID / 方法 / 协议 / 访问地址 / 状态 / 大小 / 备注）/ 应用会话表 / 统计表 / 拦截改写表 / 批量解码表；分页；底部请求详情面板（`txn-inspect-toggle`，TCP 请求同样带序列表）；有筛选时显示「列表筛选」条 | `pages/desktop.js` `txnReqTable` / `txnGroupTable` / `txnStatsTable` / `txnBlockTable` / `renderBatchView` / `renderTxnInspect` | `TxnWorkbenchPage.cs` |
| 7 | 右侧功能坞 + 状态栏 + 浮层 | 同 `SCR-WORKSPACE`（应用通道的面板目录见 `panels.md`；功能坞只列轻量面板，发送器 / 拦截器 / 修改器 / 回复器 / 重定向 / 取值器 / 对比 / 解码器等复杂面板以弹窗打开，§26.3.1） | `renderDock` / `renderDesktop` | `PanelWorkbenchPage.cs` |

### 状态与门控

| 状态 | 可见结果 |
|---|---|
| 未选目标应用 | 顶栏提示「未选择目标应用：点『获取进程』选择程序」；列表为空 / 提示先选应用 |
| 未同意 / 无目标 | 参见 `AppPickerDialog`（系统进程对话框：搜索、分组 chips 全部 / 桌面应用 / 后台进程 / 系统服务 / 已选、多选 `toggle-app`、全选当前 / 全选全部 `proc-select-all`、清空 `proc-clear`、应用并开始定向抓包 `apply-apps`） |
| 历史会话只读 | 同 `SCR-WORKSPACE`（§29.5） |
| 归属质量 | 行内 `Exact / High / Inferred / Unknown` 标签；`owner` 缺失时按 `unknown` 展示（§29.6） |

### 关键 `data-act`

`open-picker` `open-dialog`（`procs`）`proc-group` `proc-select-all` `proc-clear` `proc-refresh` `toggle-app` `apply-apps` `close-apps` `clear-apps` `remove-app` `capture-start` `capture-stop` `capture-pause` `capture-restart` `capture-clear` `breakpoint` `txn-nav` `txn-find` `txn-query-chip` `txn-query-clear` `txn-batch` `txn-inspect-toggle` `txn-group-pick`

### 防误判

- 「进程」不是静态下拉框：真实来源是系统进程服务（`IProcessCatalog` / `ListRunningAppsUseCase` / `AppPickerViewModel`），原型用 19 个演示进程（`js/data/packets.js` `APPS`）代替（`MOCK-01`）。
- 原型「应用流量 / 应用会话」的条数与聚合口径只是演示；口径以 §29.6 为准。
- **面板内容**（§26.3.2）：应用通道的声明式面板（取值器不在此列，见 `panels.md`）在标题下带 2–4 个指标卡与操作入口（`appstats` 看时序、`listfilter` 去拦截器、`codec` 去取值器等）；指标数字是演示数据（`MOCK-01`），客户端应按当前会话聚合计算。

---

<a id="scr-web"></a>
## `SCR-WEB` Web 抓包（Web 通道）

| 项 | 值 |
|---|---|
| 通道 | `web`（本地代理 + HTTPS 解密；上游 / 二级代理 / 证书见 `global.md` §7 对话框） |
| 原型入口 | `netlens-ui-platforms.html?platform=windows&page=web` |
| 客户端落点 | `src/NetLens.UI/TxnWorkbenchPage.cs`、`src/NetLens.UI/PanelWorkbenchPage.cs` |
| 规范锚点 | §26.2 · §29.2 · §29.6 · §26.4 |

### 区域

| # | 区域 | 内容 | 原型渲染函数 |
|---|---|---|---|
| 1 | 外壳 | 同 `SCR-APPS` 的标题栏 / 图标轨 / 状态栏（Web 页无左侧目标应用列表，`hasPicker` 仅 workspace / apps） | `pages/desktop.js` `renderDesktop` |
| 2 | 主工具栏（Web） | 代理 `listen`（`open-dialog:proxy`）/ 启动 / 停止 / 挂机 / 重开 / 清空 / 断点 / 六分组面板菜单 | `components/workspace-chrome.js` `renderToolbar` |
| 3 | 工作区 · 分类导航 | 请求分类（全部 / HTTP1 / HTTP2 / WebSocket / 隧道 / 已拦截）· 域名会话（全部 / 已解密 / 隧道）· 统计分析（按域名 / 处理结果 / 方法 / 协议）· 断点改写；`txn-nav` | `pages/desktop.js` `renderTxnWs`、`data/txn-analysis.js` `TXN_NAV.web` |
| 4 | 工作区 · 过滤表达式条 | 输入、查找（`txn-find`）、清空、快捷 chips HTTP/1.1 / HTTP/2 / WS / 隧道 / 已拦截、命中数、批量解码（`txn-batch`）、工具（`dock-open`） | `pages/desktop.js` `renderTxnWs` |
| 5 | 工作区 · 内容区 | 请求列表（10 列：序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注）/ 域名会话表 / 统计表 / 断点改写表 / 批量解码；底部请求详情；「列表筛选」条 | `pages/desktop.js` `txnReqTable` / `renderTxnInspect` |
| 6 | 功能坞 + 浮层 | 同 `SCR-WORKSPACE`；Web 通道面板目录见 `panels.md`（含上游与代理 / 证书与 HTTPS / Mock 服务器等原型演示面板；复杂面板同样以弹窗打开，§26.3.1） | `renderDock` |

### 状态与门控

| 状态 | 可见结果 |
|---|---|
| 代理未启动 / 已启动 | 工具栏「代理 `listen`」+ 启动 / 停止按钮；状态栏采集灯与「抓包中 / 已停止」 |
| 隧道（CONNECT）未解密 | 行内标注「加密 / 隧道」；不显示明文（B5：解密默认关闭，需显式开启 + 水印） |
| 断点三态 | `breakpoint`：关 → 仅 HTTP → 全部；开启时进入拦截改写队列（`queue-pass` / `queue-drop`） |
| 历史会话只读 | 同 `SCR-WORKSPACE` |

### 关键 `data-act`

`capture-start` `capture-stop` `capture-pause` `capture-restart` `capture-clear` `breakpoint` `open-dialog`（`proxy` / `upstream`）`txn-nav` `txn-find` `txn-query-chip` `txn-query-clear` `txn-batch` `txn-inspect-toggle` `queue-pass` `queue-drop`

### 防误判

- 原型不真的起代理、不发 TLS 握手；`httpsDecrypt` 只是布尔开关。客户端由 `NetLens.Modules.Proxy` 与证书服务负责，UI 只显示状态与规则（`MOCK-02`）。
- 「来源」列、加密状态、协议（HTTP/1.1 / HTTP/2 / WS / 隧道）来自解析与代理层元数据，不要在前端推断。
- **面板内容**（§26.3.2）：Web 通道的代码生成 `codegen`（左选请求 + 4 语言页签 + 代码块）与 Mock 服务器 `mockserver`（服务开关 + 规则表）为「左清单 + 右主体」弹窗；生成的代码模板、Mock 规则与命中计数是演示数据（`MOCK-01`），客户端由真实请求模型与本地 Mock 服务提供，不要照抄模板字符串。

---

<a id="scr-diag"></a>
## `SCR-DIAG` 归属诊断

| 项 | 值 |
|---|---|
| 原型入口 | `netlens-ui-platforms.html?platform=windows&page=diag` |
| 客户端落点 | `src/NetLens.UI/DiagPage.cs`、`src/NetLens.UI/AttributionDiagnosticsViewModel.cs` |
| 规范锚点 | §23.1（平台归属组件矩阵）· §26.2（主窗口区域） |

### 区域

| # | 区域 | 内容 | 原型渲染函数 |
|---|---|---|---|
| 1 | 指标卡 | 6 张指标卡（3 列 × 2 行）：未归属率 / Exact + High / 迟到率 / 捕获缺口 / 归属快路径 / 归属 CPU 开销（`METRICS`，含阈值与达标状态） | `pages/desktop.js` `metricCards(6)` |
| 2 | 归属分布 | 「归属分布（最近 10,000 包）」堆叠条（Exact / High / Inferred / Unknown） | `pages/desktop.js` `distBar` |
| 3 | 归属组件 | 当前平台的归属组件列表（运行中 / 降级 / 未启用），随平台不同（`META[platform].diag`，见 `global.md` §2） | `pages/desktop.js` `compRow` |
| 4 | 异常明细 | 表：迟到包与未归属（列 / 行见 `diagDetailTable`） | `pages/desktop.js` `diagDetailTable` |

> 桌面端诊断页不显示主工具栏；顶栏仍保留（会话 / 目标摘要为空 / 图标入口），右侧「规范面板」仅属于原型外壳，不是产品界面。

### 状态与门控

| 状态 | 可见结果 |
|---|---|
| 正常 | 指标卡数值 + 分布条 + 组件列表 + 明细表 |
| 空数据 | 列表空态文案（不显示旧值） |
| 移动端诊断 | 见 `SCR-MOBILE`：4 张指标卡 + 分布 + 组件 + 明细列表，顶栏「导出诊断快照」（`export-diag`） |

### 关键 `data-act`

无页面内专属动作（导航 `page`；移动端 `export-diag`）。

### 防误判

- 指标、组件名、分布比例是**按平台的真实来源示意**（原型用常量 `METRICS` 与 `META[p].diag` 演示）；客户端读 `IAttributionDiagnostics` / 真实统计，不照抄常量文案中的数字（`MOCK-01`）。

---

<a id="scr-wechat"></a>
## `SCR-WECHAT` 微信与小程序工作台

| 项 | 值 |
|---|---|
| 性质 | 独立页面，四页签；**不是第四条抓包通道**（左侧「专项」导航） |
| 原型入口 | `netlens-ui-platforms.html?platform=windows&page=wechat`（深链 `?wx=flow|packages|source|links&pkg=&file=`） |
| 客户端落点 | `src/NetLens.UI/WeChatPage.cs` |
| 规范锚点 | §32（§32.1 授权门控 · §32.9 状态机）· 《微信与小程序抓包解包解码.md》 |

### 门控状态（先判门控再画界面）

| 状态 | 条件 | 可见结果 | 原型函数 |
|---|---|---|---|
| 未启用 | 模块 `wxModuleEnabled = false` | 占位页：说明 + 启用按钮（`wx-enable`） | `pages/wechat.js` `wxDisabledPage` |
| 未授权 | 未同意授权（`wxConsent = false`） | 只显示授权页（同意 `wx-consent-agree` / 取消 `wx-consent-cancel`），不显示任何流量 / 包 | `pages/wechat.js` `wxConsentPage` |
| 已授权 | 同意后 | 环境条 + 四页签 + 内容 + 解码侧栏（按页签） | `pages/wechat.js` `renderWechatDesktop` |

### 区域

| # | 区域 | 内容 | 原型函数 |
|---|---|---|---|
| 1 | 环境条 | 微信版本、进程角色 chips（运行中 / 未发现）、能力徽标、已授权；右侧：预设抓包按钮（`wx-capture`）、刷新（`wx-refresh`）、存储（`wx-storage-open`） | `wxEnvBar` |
| 2 | 提示条 | 「微信自有流量为 MMTLS，仅显示元数据（不破解、不 MITM）；小程序 HTTPS 仅在加载合法 Key Log 时解密，界面不显示密钥内容。」 | `renderWechatDesktop` |
| 3 | 页签栏 | 流量 / 小程序包（带数量徽标）/ 源码 / 关联（`wx-tab`） | `wxTabsBar` |
| 4 | 页签 · 流量 | 流量表（按 kind 筛选 `wx-flow-kind`）、选中行打开右侧解码侧栏（文本 / Protobuf 树 / XML / Hex：`wx-decode-view`） | `wxFlowTab` / `wxDecodeSidebar` |
| 5 | 页签 · 小程序包 | 包列表（选择 `wx-pkg-pick`、解包 `wx-unpack` / 取消 `wx-unpack-cancel`、删除二次确认 `wx-delete-open` / `wx-storage-del-confirm` / `wx-storage-del-cancel`、导入 `wx-import-file` / `wx-import-dir`、发现 `wx-discover`） | `wxPackagesTab` |
| 6 | 页签 · 源码 | 文件树（`wx-file-pick`）+ 只读代码查看（`wx-source-mode` 解码 / 原文）+ 清单面板 + 风险面板 + 对比（`wx-compare-open` / `wx-compare-with` / `wx-compare-close` / `wx-diff-jump`）+ 导出（`wx-export`）/ 复制（`wx-copy`） | `wxSourceTab` / `wxViewer` / `wxInventoryPanel` / `wxRisksPanel` / `wxCompareCard` |
| 7 | 页签 · 关联 | 流量 ↔ 小程序包关联分组列表（`wx-flow-pick` / `wx-pkg-pick` / `wx-link-open` / `wx-link-run` / `wx-risk-jump`） | `wxLinksTab` |
| 8 | 存储面板 | 保留策略（最大包数 / 最大天数 / 缓存上限，`data-field="wx.retMax"` 等 + `wx-retention-save`）、缓存清理（`wx-cache-clear`）、存储位置与跳转导入（`wx-storage-goto-import` / `wx-storage-close`） | `wxStorageDialog` |
| 9 | 画像对话框 | 小程序画像 JSON（`data-field="wx.profile"` / `wx.appid`）、校验（`wx-profile-validate`）、应用（`wx-profile-apply`）、关闭（`wx-profile-close`） | `wxProfileDialog` |
| 10 | 移动端只读子集 | 见 `SCR-MOBILE`：只读流量 / 源码 / 清单，抓包 / 解包 / 导出禁用并说明 | `renderWechatMobile` |

### 关键 `data-act`（共 43 个，全量见 `actions.md` 域 `wechat`）

`wx-tab` `wx-consent-agree` `wx-consent-cancel` `wx-enable` `wx-capture` `wx-refresh` `wx-flow-kind` `wx-flow-pick` `wx-decode-view` `wx-pkg-pick` `wx-unpack` `wx-unpack-cancel` `wx-delete-open` `wx-storage-del-confirm` `wx-storage-del-cancel` `wx-import-file` `wx-import-dir` `wx-discover` `wx-file-pick` `wx-source-mode` `wx-compare-open` `wx-compare-with` `wx-compare-close` `wx-diff-jump` `wx-export` `wx-copy` `wx-link-open` `wx-link-run` `wx-risk-jump` `wx-storage-open` `wx-storage-close` `wx-storage-goto-import` `wx-retention-save` `wx-cache-clear` `wx-profile-open` `wx-profile-validate` `wx-profile-apply` `wx-profile-close` `wx-keylog` `wx-appid-save` `wx-include-unchanged` `wx-noop`

### 防误判

- 合规红线（§32 / W1–W12）：不破解 MMTLS、不读进程内存取密钥、不绕过证书固定、只读解包不重打包、不执行解包代码。原型里的「解包成功 / 源码查看」是演示数据，真实实现必须走 `NetLens.Modules.WeChat` + `PackagePathGuard` 等安全边界（`MOCK-01`）。
- `wx-noop` 是原型占位（点了无动作）；不要实现成「空操作按钮」。
- 授权门控、模块门控、删除二次确认是**强制流程**，不能因为原型可以跳页签就省略。

---

<a id="scr-mobile"></a>
## `SCR-MOBILE` 移动端外壳（Android / iOS / 鸿蒙）

| 项 | 值 |
|---|---|
| 形态 | 手机壳：状态栏（9:41 + 信号 / 电量）+ 灵动岛（iOS）/ 挖孔（其他）+ 底部手势条（iOS）+ 页面 + 底部 TabBar |
| 原型入口 | `?platform=android`（或 `ios` / `harmonyos`） |
| 客户端落点 | 客户端当前为桌面宿主（Avalonia），**不含移动端 UI**；移动端接入形态见 §23.1（A–E）与 §23.5，网关 / 控制台为 `NetLens.WebConsole` 方向（§29.7） |
| 规范锚点 | §23.1 · §23.5 · §23.6 · §29.7 · W5（移动端只读子集） |

### 页面与底部 TabBar

| 页面 `page` | 内容 | 原型渲染函数 |
|---|---|---|
| `workspace`（抓包） | 顶栏（标题 + 搜索 `m-search` + 更多 `m-more`；iOS 为大标题 + 两个圆按钮 + 归属分段「全部 / 已归属 / 未归属」`m-owner`）+ 状态卡 + 搜索条 + 工具行（配置 `open-dialog:capture` / 断点 / 清空 / 工具箱 `page:tools`）+ 快捷筛选 chips + 包卡片列表 + FAB | `pages/mobile.js` `renderWsMobile` |
| `apps`（应用） | 同 `workspace` 列表 + 底部 Sheet「选择应用」（`toggle-app` / `apply-apps`，复用应用选择列表片段） | `renderMobileSheet` |
| `wechat`（微信） | 微信工作台只读子集：流量 / 源码 / 清单只读，抓包 / 解包 / 导出禁用并说明（W5） | `pages/wechat.js` `renderWechatMobile` |
| `tools`（工具） | 工具页：只列 `mobile:true` 且当前通道可见的面板（`mobile-panel` 打开底部 Sheet，`mobile-panel-close` 关闭）+ 会话 / 配置 chips + 说明「移动端只读子集」 | `renderToolsMobile` / `renderMobilePanel` |
| `diag`（诊断） | 4 张指标卡 + 归属分布 + 归属组件 + 异常明细列表；顶栏导出诊断快照（`export-diag`） | `renderDiagMobile` |

- TabBar 项：抓包 / 应用 / 微信 / 工具 / 诊断（`data-act="page"`）；iOS 与鸿蒙额外在 TabBar 追加「会话」「设置」（`open-dialog:sessions|config`）。
- 「更多操作」动作表（`m-more` → `m-more-close`）：导出诊断快照、导出当前过滤为 HAR、打开归属诊断。

### 状态与门控

| 状态 | 可见结果 |
|---|---|
| 搜索无结果 | 列表空态「没有匹配的包：清空搜索或切回『全部』」 |
| 面板在移动端不可用 | 不出现（工具页只列 `mobile:true` 面板）；桌面专属面板打开时显示原因占位（W5） |
| 微信未授权 / 未启用 | 同 `SCR-WECHAT` 的只读门控说明 |
| 平台差异 | iOS：大标题 + 分段控件 + 灵动岛 + 底部手势条；Android：Material 顶栏 + 挖空；鸿蒙：顶栏 + 挖孔 + TabBar 追加会话 / 设置 |

### 关键 `data-act`

`page` `m-search` `m-more` `m-more-close` `m-owner` `mobile-panel` `mobile-panel-close` `open-dialog` `capture-clear` `breakpoint` `close-detail` `open-menu` `export-har` `export-diag` `apply-apps` `close-apps`

### 防误判

- 移动端原型是**形态演示**（§23.1），不是当前桌面客户端的实现清单；不要把移动 CSS / 底部 Sheet 直接当 Avalonia 页面需求。
- 「只读子集」是产品约束（W5）：移动端不提供发送器 / 修改器 / 回复器 / 重定向 / 转发器 / 取值器 / 拦截器 / 解码器的写操作。
- 移动端包详情抽屉含 TCP 序列表（与桌面共用 `ui-kit.js` `tcpSeqTable`，数值同属原型模拟 `MOCK-11`）。
- 面板承载面（§26.3.1）在移动端不生效：没有右侧功能坞与面板弹窗；`openPanel(id)` 在非桌面平台只记 `dockPanel`，`mobile:true` 面板一律从工具页以底部全屏 Sheet（`mobilePanel`）打开。
