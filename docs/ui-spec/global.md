---
layer: description
role: 全局壳层与交互契约（外壳、平台矩阵、主题与缩放、快捷键、命令面板、Toast、9 个固定对话框 + 面板弹窗 + 面板内容件）
normative: true
source_of_truth: docs/UI设计与交互规范-v3.8.md（§23 / §24 / §26.2 / §26.3 / §27 / §30）
prototype: docs/ui-prototype/netlens-ui-platforms.html（UI 演示层，v3.26）
---

# 全局壳层与交互（`docs/ui-spec/global.md`）

> 本文件覆盖「不属于某个页面、但每个页面都会用到」的约定：桌面外壳、平台差异、主题 / 缩放、全局快捷键、命令面板、Toast、对话框、上下文菜单 / 字节查看器入口。
> 页面级内容见 `screens.md`；面板见 `panels.md`；按钮动作见 `actions.md`；字段见 `fields.md`；反误判见 `prototype-vs-src.md`。

## 1. 桌面外壳（共享）

| 区域 | 位置 | 内容 | 客户端落点 |
|---|---|---|---|
| 窗口标题栏 | 窗口最上 | 平台装饰（Windows 右上三键 / macOS 左上交通灯 / Linux HeaderBar）；原型用 `win-min` / `win-max` / `win-close` 演示三键 | `MainWindow.cs` / `ShellChrome.cs` |
| 左侧图标轨 | 窗口左（64 px） | 主导航：抓包工作台（`nic`）/ 应用抓包（`app`）/ Web 抓包（`web`），每项带采集点；分隔线后 归属诊断 / 微信小程序（未启用 `关`、未授权 `!` 徽标）；底部 会话（数量徽标）/ 配置 | `MainWindow.cs` |
| 顶栏（42 px） | 图标轨右侧首行 | 会话按钮（打开会话管理；只读会话带「只读」）、目标摘要（按通道：网卡 / Web 代理 / 已选应用）、右侧图标：上下文配置入口、命令面板、左侧列表显隐（`toggle-picker`）、配置中心 | `MainWindow.cs` / `ShellChrome.cs` |
| 主工具栏 | 顶栏下 | 仅三个抓包页（`workspace` / `apps` / `web`）显示；按通道给出采集动作 + 右侧六分组面板菜单（`pmenu` → `panel`；承载面 `dialog` 的复杂面板项带「弹窗」徽标，§26.3.1），见 `screens.md` 各页区域 4 | `CapturePage.cs` / `TxnWorkbenchPage.cs` |
| 左侧选择列表 | 内容区最左 | 网卡（`workspace`）或目标应用（`apps`）列表，可折叠为 34 px 细轨（`toggle-picker`）；`web` 与 `diag` 无 | `CapturePage.cs` / `TxnWorkbenchPage.cs` |
| 工作区内容 | 中部 | 由页面决定（见 `screens.md`） | 各页面类 |
| 右侧功能坞 | 内容区最右 | 面板页签（`dockPanels()`，只列**轻量**面板）+ 面板体 + 页脚（`序号 / 总数 · 通道 · 协议族 · 采集状态`）；网卡页为可收起抽屉（默认收起，`dock-open` 展开 / `dock-close` 收起）；内容多且复杂的 29 个面板以面板弹窗承载（§26.3.1） | `PanelWorkbenchPage.cs` |
| 状态栏 | 窗口最下 | 采集状态、包数 / 字节、过滤后显示数、通道摘要；右侧服务开关（`svc-toggle`：代理 / API / WebHook / MCP） | `MainWindow.cs` / `CapturePage.cs` |
| 浮层 | 最上层 | 命令面板、对话框、面板弹窗（`panel-dlg`）、字节查看器、上下文菜单、Toast | `MainWindow.cs` / 各窗口类 |

> **原型工具外壳（不是产品 UI）**：页面最顶部的深色 `shell-bar`（六平台切换、五页面切换、主题按钮、强调色色点）、其下方的「演示控制 · 非产品 UI」条（`sim-toggle` 暂停 / 继续模拟、`sim-step` 单步一轮、`sim-speed` 倍速 1× / 2× / 4× / 0.5×、`sim-reset` 重置会话为初始快照 `SESSION_BASE`）与最右侧的「设计规范」面板（`js/pages/spec.js` `renderSpec`）只是原型的演示控制台与令牌自检，客户端**没有**这些块。实现时不要画出来：采集启停见 `capture` 域与 §28.1，浏览器模拟见 `MOCK-09` / `MOCK-11`。

## 2. 平台矩阵（六端）

| 平台 | 形态 | 视觉风格 | 导航 | 采集方式 | 勾选形状 | 桌面 / 移动 |
|---|---|---|---|---|---|---|
| `windows` | 桌面全功能（主战场）· Windows 10 22H2+ / 11（x64、Arm64） | Fluent | 左侧 NavigationView + 顶部命令栏 | WinDivert NETWORK 层 | 方 | 桌面 |
| `linux` | 桌面全功能 · Ubuntu 22.04+ / Debian 12+ / Fedora 38+（无 WinDivert 路径） | Adwaita | 左侧 Sidebar + HeaderBar | AF_PACKET · CAP_NET_RAW | 方 | 桌面 |
| `macos` | 桌面全功能 · macOS 13+（Apple Silicon / Intel，直装版优先） | macOS | 左侧半透明 Sidebar + 统一工具栏 | BPF · libproc | 方 | 桌面 |
| `android` | 移动端（手机 / 平板）· Android 10+（API 29+）· VPN 模式精简抓包 | Material 3 | 底部 NavigationBar + TopAppBar | VpnService TUN | 方 | 移动 |
| `ios` | 移动端伴侣 · iOS 16+ · 远程 CoreHost 查看 + 本机代理 / 隧道（需 entitlement） | iOS | 底部 TabView + 大标题 | 远程 CoreHost | 圆 | 移动 |
| `harmonyos` | 移动 / 平板 / PC 伴侣客户端 · HarmonyOS NEXT（API 12+）· ArkTS / ArkUI | HarmonyOS Design | 底部 Tabs + 顶部标题栏 | 远程 CoreHost | 圆 | 移动 |

- 各平台的控件圆角、行高、最小触控目标、动效时长等令牌见 `design/tokens/platform-tokens.json`（唯一来源）与 §23.6；原型里的 `META`（`js/data/platforms.js`）只是展示副本。
- 平台差异实现按 §23.3 / §23.4 的平台抽象（`IPlatformCapabilities` 等契约）落地，**不要**在页面里写 `if (platform === …)` 散落分支。

## 3. 主题、强调色、设计令牌、界面缩放

| 项 | 约定 | 原型位置 | 客户端落点 |
|---|---|---|---|
| 主题 | 三态偏好：亮色 → 暗色 → 跟随系统（`matchMedia('(prefers-color-scheme: dark)')` 监听，系统切换时重绘） | `js/core/state.js` `themePref`、`js/data/tokens.js` | `UiTheme.cs` / `IThemeService` |
| 强调色 | 7 档预设：平台默认、海洋蓝 `blue`、靛蓝 `indigo`、青碧 `teal`、琥珀 `amber`、玫红 `rose`、紫罗兰 `violet`；亮暗各一套 `accent / accentFg / accentSoft / accentText / selected` | `js/data/tokens.js` `ACCENT_PRESETS` | `UiTheme.cs` |
| 设计令牌 | **唯一来源** `design/tokens/platform-tokens.json`；要求 6 端 × 亮暗 6 组对比度 ≥ 4.5:1（WCAG AA），由 `tests/contrast.check.js` 校验副本一致 | `js/data/tokens.js`（副本，禁抄） | `design/tokens/platform-tokens.json` → `UiTheme` / 绑定 |
| 界面缩放 | 6 档：`0.8 / 0.9 / 1.0 / 1.1 / 1.25 / 1.5`；`Ctrl+=` 放大、`Ctrl+-` 缩小、`Ctrl+0` 复位；作用于整个界面 | `js/data/shortcuts.js` `SHORTCUT_ZOOM_LEVELS` | `UiZoom.cs` |
| 外观配置 | 配置中心「外观与交互」：主题、密度（紧凑 / 标准 / 宽松）、斑马纹、面板切换动效 | `js/components/dialogs.js` `cfgPane('appear')` | `ConfigPage.cs` |

## 4. 全局快捷键（8 条，可改键）

默认表与客户端 `UiShortcutMap` 同 Id、同顺序（`docs/ui-prototype/js/data/shortcuts.js` ←→ `src/NetLens.UI/UiShortcutMap.cs`）：

| 命令 Id | 默认键 | 名称 | 触发行为 | 客户端落点 |
|---|---|---|---|---|
| `sessions.import` | `Ctrl+O` | 会话管理·导入 | 打开会话管理并进入导入 | `MainWindow.cs` / `LibraryPage.cs` |
| `sessions.export` | `Ctrl+E` | 会话·导出 | 导出当前会话 | `MainWindow.cs` / `LibraryPage.cs` |
| `page.refresh` | `F5` | 当前页刷新 | 重新查询 / 刷新当前页 | `MainWindow.cs` |
| `flow.follow` | `Ctrl+Shift+F` | 追踪流 | 打开追踪流（需选中包） | `FollowStreamWindow.cs` |
| `command.palette` | `Ctrl+K` | 命令面板 | 开关命令面板 | `CommandPalette.cs` / `MainWindow.cs` |
| `zoom.in` | `Ctrl+=` | 界面·放大 | 放大一档 | `UiZoom.cs` |
| `zoom.out` | `Ctrl+-` | 界面·缩小 | 缩小一档 | `UiZoom.cs` |
| `zoom.reset` | `Ctrl+0` | 界面·复位缩放 | 回到 1.0 | `UiZoom.cs` |

改键规则（与 `UiShortcutMap.TrySet` 文案一致）：

| 输入 | 结果 |
|---|---|
| 单独按修饰键（Ctrl / Shift / Alt） | 忽略并继续等待 |
| `Esc` | 取消改键（不写入），或在捕获窗中关闭 |
| 无修饰键的字母 / 数字 / 符号键（如裸 `X`、`K`） | 拒绝并原位提示：`无修饰键的字母 / 数字 / 符号键会抢占输入框，请加 Ctrl / Shift / Alt，或改用 F1–F12。` |
| `Esc` 作为目标键 | 拒绝并原位提示：`Esc 是系统级取消键，不能绑定为命令快捷键。` |
| 与其它命令手势重复 | 拒绝并指明占用命令：`该手势已被「命令面板」占用：Ctrl+K。` |
| 合法组合（如 `Ctrl+Shift+E`） | 立即生效；旧键位随即失效；`Ctrl` 与 `⌘` 等价 |
| 配置中心「快捷键」页 | 每条：名称 / 当前手势（等宽，改键后强调色）/ 改键（`shortcut-rebind`）/ 恢复默认（`shortcut-reset`，未改键置灰）；状态行「共 8 条全局快捷键，全部为默认键位」或「其中 N 条已改键」；下方保留页内固定快捷键对照表 |
| 持久化 | 原型存 `localStorage('netlens.uiShortcuts.v1')`（模拟）；**客户端落盘走设置存储**，损坏时按默认表启动不覆盖原文件 |

> `F5` 在 v3.21 起是「当前页刷新」，不再是「开始抓包」；采集中断 / 续用工具栏按钮，避免与浏览器 / 系统刷新语义冲突。

## 5. 命令面板（`Ctrl+K` / `⌘+K`）

| 项 | 约定 |
|---|---|
| 入口 | 顶栏搜索图标或全局快捷键 `command.palette`；再按一次关闭 |
| 分组 | 跳转页面（5 项：工作台 / 应用 / Web / 诊断 / 微信）、打开面板（当前通道可见面板，`panel:<id>`）、常用动作（19 项：开始 / 停止 / 挂机 / 重开 / 清空、捕获过滤、进程、代理、会话管理、配置中心、新建 / 保存 / 导出会话、列表显隐、批量解码、字节查看器、主题、功能坞开合） |
| 键盘 | `↑` / `↓` 选择、`Enter` 执行、`Esc` 关闭；中文输入法组合中不触发执行 |
| 最近使用 | 空查询时把最近执行的 5 条置顶为「最近使用」分组（`page:` / `panel:` / `dialog:` / `act:` 前缀 id）；原型存 `localStorage('netlens.cmdRecent.v1')`，客户端走设置存储 |
| 客户端落点 | `src/NetLens.UI/CommandPalette.cs`、`MainWindow.cs` |

## 6. Toast 浮条

| 项 | 约定 |
|---|---|
| 位置与堆叠 | 右下角纵向堆叠；同屏最多 3 条（超出移除最早一条）；4 秒后自动移除 |
| 级别 | `info`（中性）/ `success`（绿）/ `warning`（琥珀）/ `error`（红），配色取当前主题状态色令牌 |
| 无障碍 | `aria-live="polite"`；不抢焦点、不阻塞点击 |
| 与日志分工 | Toast 只做即时反馈；历史消息归日志面板（`log` 面板 / `LogPanel.cs`） |
| 客户端落点 | `MainWindow.OnNotified` / `INotificationService`（`IObserver` 订阅） |
| 防误判 | 原型里很多动作只 `toast(...)`；真实实现必须有用例副作用，Toast 只是结果提示（`MOCK-04`） |

## 7. 对话框（9 个固定对话框 + 面板弹窗）

> 原型里「会话管理」「配置中心」以**对话框**形态演示；客户端里它们是独立页面（`ShellPage.Sessions` → `LibraryPage.cs`、`ShellPage.Config` → `ConfigPage.cs`），内容与页签一致。其余对话框在客户端为模态窗口 / 内嵌面板。**以客户端页面形态为准，不要为了对齐原型把页面改回对话框。**
>
> 另有一类 modal 不是固定对话框，而是由**承载面为 `dialog` 的工作台面板**动态弹出的**面板弹窗**（`panel-dlg`，§26.3.1），见本节末「面板弹窗」小节；9 个固定对话框仍是 `data-dialog` / `state.dialog` 那一套。

<a id="dlg-capture"></a>
### `DLG-CAPTURE` 捕获配置（`data-dialog="capture"`）

- **入口**：移动端顶栏 / 工具行「配置」（`open-dialog:capture`）；配置中心「捕获与解析」页签同源。
- **内容**：协议解析开关 `cap.tcp / cap.udp / cap.http / cap.https / cap.ws`（关闭只影响解析，不影响抓帧）；抓包范围 `cap.scope`（全部流量 / 仅目标应用）；`cap.forceTcp`（跳过 TLS 解密）；默认抓包模式 `cap.defaultMode`；`nic.promisc`；捕获数量 `captureLimit`。
- **底部**：取消（`dialog-close`）/ 保存配置（`dialog-save`）。
- **客户端落点**：`ConfigPage.cs`；规范 §27.3。

<a id="dlg-proxy"></a>
### `DLG-PROXY` 代理服务器配置（`data-dialog="proxy"`）

- **入口**：Web 页工具栏「代理 `listen`」与顶栏代理设置图标（`open-dialog:proxy`）。
- **内容**：`proxy.socks5`、`proxy.http`、`proxy.upstream`（启用二级代理）、`proxy.upstreamAddr`、`proxy.bypass`；「二级代理列表…」跳 `DLG-UPSTREAM`。
- **底部**：取消 / 保存（`dialog-save`）。
- **客户端落点**：`ConfigPage.cs`；规范 §27.3 / §29.6（端口冲突给可操作错误）。

<a id="dlg-upstream"></a>
### `DLG-UPSTREAM` 二级代理（`data-dialog="upstream"`）

- **内容**：上游列表（地址 / 类型 HTTP·SOCKS5 / 启停 `upstream-toggle` / 删除 `upstream-del`）+「添加二级代理」（`upstream-add`，默认 `127.0.0.1:8888` HTTP 未启用）。
- **底部**：返回 `DLG-PROXY` / 完成（`dialog-close`）。
- **客户端落点**：`ConfigPage.cs`。

<a id="dlg-nic"></a>
### `DLG-NIC` 网卡与捕获过滤器（`data-dialog="nic"`）

- **入口**：网卡页工具栏「捕获过滤…」与顶栏图标。
- **内容**：网卡列表选择（`nic-select`）；混杂模式 `nic.promisc`、快照长度 `nic.snaplen`、缓冲 `nic.buffer`、立即模式 `nic.immediate`、BPF 表达式 `nic.bpf`、预设（`bpf-preset`）、应用（`nic-apply`）；关闭（`dialog-close`）。
- **客户端落点**：`ConfigPage.cs` / `CapturePage.cs`；规范 §28.1。

<a id="dlg-procs"></a>
### `DLG-PROCS` 系统进程（`data-dialog="procs"`）

- **入口**：应用页工具栏「获取进程」、「+」按钮、`open-picker`。
- **内容**：搜索框（`data-role="proc-query"`）；分组 chips 全部 / 桌面应用 / 后台进程 / 系统服务 / 已选（`proc-group`）；进程行复选（`toggle-app`）；「全选当前」（`proc-select-all`）/「全选全部」（`value=all`）/「清空」（`proc-clear`）；刷新（`proc-refresh`）。
- **底部**：取消（`dialog-close`）/「开始定向抓包（N）」（`apply-apps`，未选时禁用）。
- **客户端落点**：`AppPickerDialog.cs` / `AppPickerViewModel.cs`；规范 §28.1。

<a id="dlg-sessions"></a>
### `DLG-SESSIONS` 会话管理（`data-dialog="sessions"`）

- **入口**：图标轨「会话」/ 顶栏会话按钮 / 移动端 TabBar「会话」/ 全局快捷键 `sessions.import`。
- **内容**：会话列表（切换 `sess-switch`、删除 `sess-del`、名称行 `data-role="sess-name"`）；新建（`sess-new`）、保存（`sess-save`）、导出（`sess-export-id`）、导入（`sess-import`，支持 pcap / pcapng / HAR / SAZ，版本校验失败拒绝并保留原数据）。
- **客户端落点**：`LibraryPage.cs`（客户端为**页面**，非对话框）；规范 §27.2。

<a id="dlg-config"></a>
### `DLG-CONFIG` 配置中心（`data-dialog="config"`）

- **入口**：图标轨「配置」/ 顶栏齿轮 / 移动端「设置」/ 命令面板。
- **页签（`CFG_TABS`，8 个，`cfg-tab`）**：捕获与解析 `capture` · 代理与上游 `proxy` · 本地服务 `service` · 存储与导出 `storage` · 隐私与安全 `privacy` · 外观与交互 `appear` · 快捷键 `keys` · 关于 `about`。
- **底部**：状态（「已保存」/「● 有未保存修改」）、恢复默认（`cfg-reset`）、保存配置（`cfg-save`）。
- **字段**：`cap.*` `nic.*` `proxy.*` `services.*` `api.port` `mcp.port` `webhook.url` `storage.*` `privacy.*` `appear.*` 与快捷键卡片（见 §4）；全量见 `fields.md`。
- **客户端落点**：`ConfigPage.cs`（客户端为**页面**）；规范 §27.3。

<a id="dlg-http-response"></a>
### `DLG-HTTP-RESPONSE` 发送器 · 响应查看（`data-dialog="http-response"`）

- **入口**：HTTP 发送器「查看响应」（`http-response`）。
- **内容**：只读：目标、状态（如 `200 OK · 34ms · 128 B`）、响应头、正文预览；「复制全部」（`http-resp-copy`）。
- **客户端落点**：`ComposerPanel.cs`；规范 §26.4.6。

<a id="dlg-about"></a>
### `DLG-ABOUT` 关于 NetLens（`data-dialog="about"`）

- **入口**：配置中心「关于」页签 / 关于入口。
- **内容**：版本、许可（MIT）、第三方与合规声明、检查更新入口（`update` 面板 / `UpdatePanel.cs`）。
- **客户端落点**：`MainWindow.cs` / `UpdatePanel.cs`。

<a id="dlg-panel"></a>
### 面板弹窗（`panel-dlg`，承载面 `dialog`，§26.3.1）

> 不是固定对话框，而是由承载面为 `dialog` 的工作台面板动态弹出的模态窗（内容多且复杂：多页签、长文本 / 大段输出、列表 + 编辑 / 发送 / 复合操作、并排对照）。`panelDialog` 与上面 9 个固定对话框（`state.dialog`）互斥；复杂面板名单 29 个见 `panels.md`「承载面」列（`弹窗（dialog）`）。

| 项 | 约定 |
|---|---|
| 入口 | 工具二级菜单（`pmenu`，复杂面板项带「弹窗」徽标 `.pm-tag`）、命令面板 `panel:<id>`、`data-act="panel"`、`goto-panel`、深链 `?panel=<id>`（桌面直达弹窗）、右键「改包 / 追踪流」、快捷键 `flow.follow`；统一由 `openPanel(id)` 分流（`PANEL_BY_ID[id].surface === 'dialog'` 且桌面平台 → `state.panelDialog`；否则改走 `dockPanel`） |
| 结构 | `section.dlg.panel-dlg`：头（面板图标 + 面板名 + 分组标签 + 「复杂面板 · 弹窗」小标 + 关闭）、体 `.panel-dlg-body`（`renderPanelBody(id)`，隐藏体内 `.dp-title`，`data-scroll="paneldlg"`）、脚（说明 + 「关闭」） |
| 尺寸 | 宽 `min(920px, calc(100% - 72px))`、最大高 `calc(100% - 48px)`；≤720 px 视口 `calc(100% - 24px)` |
| 关闭 | `dialog-close` / Esc 逐层：先关 `state.dialog`（含改键捕获窗），再关 `state.panelDialog`；点遮罩关闭；关闭后不改变原功能坞所选面板 |
| 互斥 | 打开面板弹窗时清 `state.dialog`；`state.dialog` 打开时 `renderDialogs` 只渲染顶层对话框；任一弹窗打开时全局快捷键不触发（Esc 除外） |
| 移动端 | 不适用：移动端无右侧功能坞与面板弹窗，`mobile:true` 面板从工具页以全屏 Sheet（`mobilePanel`）打开（§26.3.1 / §29.7） |
| 客户端落点 | `WorkspacePanelCatalog.cs`（`WorkspacePanelPlacement`）→ `PanelWorkbenchPage.cs` / `PanelWorkbenchViewModel.cs` 路由；窗口宿主与 `IDialogService`（`Services/UiServiceContracts.cs`）扩展；不要照抄 `state.panelDialog` / `openPanel`（`MOCK-12`）；规范 §26.3.1 |

<a id="panel-content"></a>
### 面板内容件（指标条 / 双栏 / 清单 / 代码块 / 字段校验 / 易用性，§26.3.2）

> v3.24 起面板内容分两种形态：声明式面板（`specPanel`，只读表 + 操作）与内容型弹窗面板（`follow` / `editpkt` / `replay` / `mockserver` / `codegen`）。两者共用同一套内容件，客户端在 `PanelWorkbenchPage` 各面板视图里按同一层次组织（标题 → 指标 → 说明 → 主内容 → 操作 → 注记）。
> v3.25 起**三通道 63 个面板（可见 71 项）标题下都有 2–4 个指标卡**（专用渲染面板也补齐：详情 / 封包 / 数据流量 / 规则四件 / 发送器 / HTTP 发送器 / 工具箱 / 日志 / 网卡 / 协议分层 / 端点 / 专家 / AI-MCP / 本地 API / WebHook / 转发器）；`dpCols` 双栏扩到 7 个弹窗面板（另加 `values` 取值器、`decoder` 解码器），并新增来源 / 说明卡 `.dp-card`。
> v3.26 起补**易用性**：双栏左清单可过滤（`dpFilter`，`state.dpQuery`，计数「匹配 / 总数」，`Esc` 清空）；空清单 / 无匹配 / 无数据统一用空状态 `dpEmpty`（原因 + 主操作）；功能坞标题栏可「放大到弹窗」（`panel-expand`）；面板底部「相关面板」行（`PANEL_RELATED`，按通道裁剪）；HTTP 发送器表单实时校验（非法标红并禁用发送）；长表格表头吸顶；清单项 `↑` / `↓` 键盘切换。

| 内容件 | 原型类 / 函数 | 用法约定 | 客户端落点 |
|---|---|---|---|
| 指标条 | `.kpi-row` / `.kpi`（`kpiRow([[标签, 值, 副标?], …])`） | 面板标题下的 2–4 个数字，必须能从面板数据算出（会话数 / 包 / 字节 / 命中数等）；窄坞自动 2 列，弹窗铺满；不写装饰性文案 | 面板视图顶部的只读指标区（绑定 ViewModel 统计属性，不做动画计数） |
| 双栏 | `.dp-cols` / `.dp-col-side` / `.dp-col-main`（`dpCols(side, main)`） | 仅用于「多选一 → 看详情」的弹窗面板（7 个：`follow` / `editpkt` / `replay` / `mockserver` / `codegen` / `values` / `decoder`）；左栏为清单（`dpItem`：选中态 `.on`，点击触发 `follow-pick` / `codegen-pick` / `replay-pick` / `value-pick` / `decoder-pick` 等）；≤720 px 视口叠为单列 | 对话框窗口内的两列布局（Grid，列宽 `minmax(176px, 236px) / *`），窄窗时降为上下 |
| 来源卡 | `.dp-card`（标题 + `.mono` 来源 + `.dp-hint` 口径） | 右主体里说明「这个对象是什么、数据从哪来」：取值器（来源 / 求值规则）、解码器（名称 · 类型 + 描述）；不写可编辑控件 | 只读卡片（`Border` + 两行文本），与指标条同宽 |
| 清单项 | `.dp-item`（`dpItem(on, act, value, title, sub)`） | 每项两行：主文本（标题 / 方法 + URL）+ 次要说明（序号 · 协议 · 字节）；选中项描边用强调色 | 列表项控件（选中态由 ViewModel 驱动） |
| 代码块 | `.code-block` / `.code-head` | 等宽、可横向滚动（`white-space: pre`）；语言切换用 `seg`（`codegen-lang`）；代码文本只含方法 / URL / 示例体，**不写 Cookie / Authorization** | 只读等宽文本区（`TextBox IsReadOnly` / `SelectableTextBlock`） |
| 字段校验 | `.edit-table` / `.chk-val.ok｜.bad` | 输入即校验（`edit.*` 走 `data-field` 写回草稿），失败标红并在按钮上禁用提交；校验通过才允许发送，失败不改变原包 | 表单 + 校验器（与拦截器 / 发送器共用同一校验实现），错误文案放在字段旁 |
| 状态行 | `.send-status`（`.warn` 为失败 / 警告） | 每次操作后就地说明结果（已发次数、已停止、校验失败原因），不依赖 Toast 承载关键信息 | 面板内状态文本（同时可发 Toast，但状态行必须保留） |
| 过滤框 | `.dp-filter` / `dpFilter(pid, ph)` | 双栏左清单顶部的单行过滤（`data-role="dp-filter"` 写 `state.dpQuery[pid]`，大小写不敏感，`Esc` 清空）；有过滤词时 `.dp-count` 显示「匹配 / 总数」；无命中显示空状态 +「清除过滤」`panel-filter-clear`；5 个面板：`values` / `decoder` / `follow` / `codegen` / `replay` | 清单上方 `TextBox`（ViewModel 过滤属性 + 过滤后集合），不做服务端查询 |
| 空状态 | `.dp-empty` / `dpEmpty(icon, title, hint, action)` | 无数据 / 无匹配 / 无该类型时给「图标 + 标题 + 原因 + 主操作」，不留空白或单句灰字；动作按场景给（添加表达式 / 清除过滤 / 开始抓包 / 去 Web 抓包） | 空态占位控件（`PanelWorkbenchPage` 各面板空集合模板） |
| 相关面板 | `.dp-related` / `.dp-rel` / `PANEL_RELATED` / `relatedPanels(id)` | 面板底部「相关面板」快捷入口：每面板 2–3 个候选，按当前通道可见性裁剪、去自身；桌面走 `panel` 分流（复杂面板开弹窗），移动端只列 `mobile` 面板（`mobile-panel`） | 面板底部按钮行（跳转走 `WorkspacePanelPlacement` 路由，同 `openPanel` 语义） |
| 放大查看 | `panel-expand`（功能坞标题栏 `expand` 图标） | 轻量面板可放大到弹窗（同一 `renderPanelBody`，更宽）；弹窗标识「功能坞面板 · 放大查看」；关闭（Esc / 遮罩 / 关闭）回到原功能坞面板；`dockPanel` 指向复杂面板时放大回落详情 | 功能坞标题栏「放大」命令 → 以对话框窗口 / 工具窗承载同一面板视图（`WorkspacePanelPlacement`） |
| 指标口径 | 全部由当前数据算出（计数 / 合计 / 极值 / 状态枚举），查询无结果时显示「—」而不是 0 | 原型：`kpiRow` 的入参在渲染时即时计算；**不写装饰性趋势、不做按钮**；客户端用服务 DTO 聚合结果绑定，不在 UI 侧造数（`MOCK-01`） | 面板 ViewModel 统计属性（只读） |

## 8. 上下文菜单与字节查看器（入口索引）

| 能力 | 触发 | 说明 | 详细契约 |
|---|---|---|---|
| 包上下文菜单 | 右键 / `Shift+F10` / 长按 / `⋯` 溢出按钮（`open-menu`，`data-trigger` 区分来源） | 平台形态见 §24.3（Windows Fluent 菜单 / macOS vibrancy / 移动底部动作表）；动作见 `actions.md` 域 `packet-view` | 规范 §24.1；客户端 `ContextMenuView.cs` / `PacketContextMenu.cs` |
| 字节查看器 | `Ctrl+Shift+B` / `open-bin` / 详情动作条 | 三栏（偏移 / Hex / 文本），每行字节 8 / 16 / 32，偏移基数 `0x`/`dec`，编码 Auto / ASCII / UTF-8 / Latin-1，大小写，查找（`bin-find-*`），选区备注（`bin-note-*`），来源切换（原始帧 / 载荷 / 重组流 / 明文 / 改包预览），协议分区色带；选项路由 `bin-set` | 规范 §24.2；客户端 `PacketDetailWindow.cs` / `HexDumpFormatter.cs` / `HexTextView.cs` |
| 追踪流 | `Ctrl+Shift+F` / 右键「追踪流」 | 打开追踪流窗口（服务端 / 客户端 / 双向） | 规范 §24 / §26.4；客户端 `FollowStreamWindow.cs` |
| TCP 序列表 | 包详情 / 右坞面板 / 移动抽屉详情（随详情区块渲染）；网卡底部面板「序列表」页签（`nic-inspect-pane`，与「字节」页签互切） | 按端点对归流，列出该流每个 TCP 包的相对 Seq / 相对 Ack / 载荷 / 窗口 / 标志 / 标记（重传、乱序、补缺口、零窗口、窗口更新、迟到）；当前包所在行高亮，点击行 `select-packet` 选中对应包；非 TCP 包给空态。**数值是原型模拟（`MOCK-11`）**，客户端应展示协议树解析结果 + `TcpReassembler` 判定 | 规范 §23（协议树）· §24.1 · §29.6；客户端 `CapturePage.cs` / `PacketDetailWindow.cs` / 工具箱面板 |

## 9. 防误判（全局层）

1. 原型顶部外壳栏 + 演示控制条（`sim-*`，暂停 / 单步 / 倍速 / 重置）+ 右侧「设计规范」面板 = 原型工具，不是产品界面（`MOCK-09` / `MOCK-11`）。
2. 原型 `localStorage`（快捷键覆盖、命令面板最近使用）只是演示持久化，客户端走设置存储（`MOCK-05`）。
3. 原型「会话管理 / 配置中心」是对话框，客户端是页面；消息形态不同，内容契约相同。
4. 原型 `toast(...)` 的动作不是需求闭环，见 `MOCK-04`；日志面板才是历史记录归属。
5. 令牌值只认 `design/tokens/platform-tokens.json`；不要从 `js/data/tokens.js` 或 CSS 变量反抄（`MOCK-10`）。
6. 平台差异走平台抽象契约（§23.4），不要在页面类里按平台名散落分支。
7. 面板弹窗（`panel-dlg`）是原型承载面分流的演示外壳：`state.panelDialog` / `openPanel(id)` / `PANEL_SURFACE_DIALOG` 不是客户端 API；客户端按 §26.3.1 用面板放置（`WorkspacePanelPlacement`）与对话框窗口 / 工具窗承载（`MOCK-12`）。
8. 面板内容里的 `REPLAY_SCHEMES` / `MOCK_RULES` / `EDIT_CFG` / 追踪流重组文本都是演示数据（`MOCK-01`）：重放走真实发送服务与方案存储，Mock 走本地监听端口，编辑封包走真实校验器与改写通道，追踪流重组由 `TcpReassembler` 提供；不要照抄这些常量或 `setTimeout` 进度模拟（`MOCK-06`）。

## 10. 客户端落点速查

| 主题 | 客户端文件（`src/NetLens.UI/`） |
|---|---|
| 主窗口 / 外壳 / 页面切换 / 通知 | `MainWindow.cs`、`ShellChrome.cs`、`ShellViewModel.cs`、`MainViewModel.cs` |
| 主题 / 缩放 / 快捷键 / 命令面板 | `UiTheme.cs`、`UiZoom.cs`、`UiShortcutMap.cs`、`CommandPalette.cs` |
| 配置中心 / 会话 | `ConfigPage.cs`、`LibraryPage.cs` |
| 工作台面板宿主 | `PanelWorkbenchPage.cs`、`PanelWorkbenchViewModel.cs`、`WorkspacePanelCatalog.cs` |
| 面板承载面（功能坞 / 面板弹窗） | `WorkspacePanelCatalog.cs`（`Placement`）、`WorkspacePanelPlacement`（`src/NetLens.Kernel/Workspaces/WorkspacePanel.cs`）、`PanelWorkbenchPage.cs`、`IDialogService`（`Services/UiServiceContracts.cs`） |
| 面板内容件（指标条 / 双栏 / 清单 / 代码块 / 校验 / 易用性） | `PanelWorkbenchPage.cs` 各面板视图、`WorkspacePanelCatalog.cs`；规范 §26.3.2 |
| 上下文菜单 / 字节查看器 / 追踪流 | `ContextMenuView.cs`、`PacketContextMenu.cs`、`PacketDetailWindow.cs`、`HexDumpFormatter.cs`、`HexTextView.cs`、`FollowStreamWindow.cs` |
