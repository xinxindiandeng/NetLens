<!-- 生成文件：node tools/ui-spec.js 自动生成，请勿手改 -->
# 动作字典（`data-act` → 界面域 → 客户端落点）

> **层级**：描述层 · 规范（`docs/ui-spec/`）｜**来源**：`docs/ui-prototype/js/**` 与入口 HTML 里的 `data-act="…"`
> **统计**：231 个动作 · 17 个域 · 全部有原型处理器（`case` 分支 / `wxAction`）。
> **用法**：原型里看到一个按钮带 `data-act="xxx"` → 在下表按域定位 → 读域头「客户端落点 / 规范锚点」→ 到对应 `src/NetLens.UI/*.cs` 实现。
> **禁止**：把原型的 `case` 分支（改 `state`、`toast`、`render()`）照搬成 C#；真实行为见《UI 设计与交互规范》对应章节与 `src/NetLens.UI`。

## 域总览

| 域 key | 名称 | 动作数 | 承载界面 | 客户端落点（src） | 规范锚点 |
|---|---|---|---|---|---|
| `shell` | 壳层 · 导航 · 窗口 · 主题 | 19 | 外壳栏（平台 / 页面 / 主题 / 强调色）、左侧图标轨、顶栏、命令面板、窗口控件、Toast | `NetLens.UI/MainWindow.cs`<br>`NetLens.UI/ShellChrome.cs`<br>`NetLens.UI/UiTheme.cs`<br>`NetLens.UI/UiZoom.cs`<br>`NetLens.UI/CommandPalette.cs` | §26.2 / §27.1 / §30 |
| `capture` | 采集控制与通道开关 | 11 | 主工具栏（开始 / 停止 / 挂机 / 重开 / 清空 / 断点 / 捕获过滤）、状态栏服务开关、导入文件 | `NetLens.UI/CapturePage.cs`<br>`NetLens.UI/TxnWorkbenchPage.cs`<br>`NetLens.UI/CaptureViewModel.cs` | §28.1 / §29.2 / §29.3 / §29.4 |
| `session` | 会话管理 | 6 | 会话管理对话框 / 页面（切换 / 新建 / 保存 / 导出 / 导入 / 删除） | `NetLens.UI/LibraryPage.cs`<br>`NetLens.UI/MainWindow.cs` | §27.2 / §29.5 |
| `dialog` | 对话框 · 配置中心 · 快捷键改键 | 22 | 捕获配置 / 代理 / 二级代理 / 网卡 / 系统进程 / 会话管理 / 配置中心 / 改键弹窗 | `NetLens.UI/ConfigPage.cs`<br>`NetLens.UI/AppPickerDialog.cs`<br>`NetLens.UI/LibraryPage.cs`<br>`NetLens.UI/UiShortcutMap.cs` | §27.3 / §28.1 / §30 |
| `workspace` | 工作台通用（选中 / 详情 / 导出 / 复制） | 6 | 包列表选中与详情面板、导出 HAR / 诊断快照 / 面板文本、复制面板文本 | `NetLens.UI/CapturePage.cs`<br>`NetLens.UI/TxnWorkbenchPage.cs`<br>`NetLens.UI/LibraryPage.cs`<br>`NetLens.UI/MainWindow.cs` | §26.2 / §29.6 |
| `nic` | 网卡工作台（easytshark 风格四视图） | 11 | 左侧选择列表（网卡）、左侧分类导航、过滤表达式、数据包 / 通信会话 / 统计分析 / 进程分析、底部协议解析树与字节面板 | `NetLens.UI/CapturePage.cs` | §29.6 / §28.1 |
| `txn` | 应用 / Web 工作台（请求表四视图） | 7 | 左侧分类导航、过滤表达式、请求列表 / 应用·域名会话 / 统计分析 / 拦截改写、批量解码、底部请求详情 | `NetLens.UI/TxnWorkbenchPage.cs` | §29.6 / §28.1 |
| `packet-view` | 包详情 · 字节查看器 · 上下文菜单 | 22 | 二进制 / 文本查看器（行号、标尺、查找、选区备注、来源切换、颜色带）、右键 / 长按上下文菜单 | `NetLens.UI/PacketDetailWindow.cs`<br>`NetLens.UI/HexDumpFormatter.cs`<br>`NetLens.UI/HexTextView.cs`<br>`NetLens.UI/ContextMenuView.cs`<br>`NetLens.UI/PacketContextMenu.cs` | §24.1 / §24.2 / §24.3 |
| `sender` | 发送器 / HTTP 发送器 | 14 | TCP / UDP 发送器（方案 / 次数 / 间隔 / 启停）、HTTP 发送器（方法 / URL / 头 / 体 / 次数 / 间隔 / 响应查看） | `NetLens.UI/ComposerPanel.cs` | §26.4.5 / §26.4.6 |
| `rules` | 规则面板与拦截改写队列 | 7 | 拦截器 / 修改器 / 回复器 / 重定向 / 转发规则表、拦截队列放行与丢弃 | `NetLens.UI/RuleShellPanel.cs`<br>`NetLens.UI/RulePanelMapping.cs` | §26.4.3 / §26.4.4 / §26.4.7 / §26.4.9 / §26.4.17 |
| `toolbox` | 工具箱与协议工具 | 19 | 协议工具箱（按协议自适应工具）、编解码 / 提取 / 正则 / 进制 / 密码 / 时间戳 / 查找 | `NetLens.UI/ToolboxPage.cs`<br>`NetLens.UI/HexDumpFormatter.cs` | §26.4.13 / §28.2 |
| `panels-analyze` | 分析类面板（解码 / 比对 / 取值 / 统计 / 日志） | 14 | 解码器、封包比对、取值器、流量统计、运行日志 | `NetLens.UI/DecoderPanel.cs`<br>`NetLens.UI/ComparePanel.cs`<br>`NetLens.UI/ValuesPanel.cs`<br>`NetLens.UI/LogPanel.cs`<br>`NetLens.UI/PanelWorkbenchPage.cs` | §26.4.8 / §26.4.10 / §26.4.11 / §26.4.12 / §26.4.14 |
| `services` | 本地服务与自动化（API / MCP / WebHook / 转发器） | 5 | API 与中控、MCP、WebHook、转发器面板 | `NetLens.UI/ApiPanel.cs`<br>`NetLens.UI/McpPanel.cs`<br>`NetLens.UI/WebHookPanel.cs`<br>`NetLens.UI/ForwarderPanel.cs` | §26.4.15 / §26.4.16 / §26.4.17 / §26.4.18 |
| `panels-content` | 面板内容件（指标条 / 双栏 / 清单 / 代码块 / 字段校验 / 易用性） | 15 | 弹窗面板的内容型交互：追踪流（选流 / 复制重组）、代码生成（语言页签 / 来源请求 / 复制）、批量重放（方案切换 / 启停）、编辑封包（字段校验 / 发送 / 恢复）、Mock 服务器（服务开关 / 规则增删启停）；以及声明式面板的指标条与操作入口（左清单选中项：`follow-pick` / `codegen-pick` / `replay-pick` / `value-pick` / `decoder-pick`）；面板易用性：双栏左清单过滤（`data-role="dp-filter"` 写 `state.dpQuery`，空态「清除过滤」`panel-filter-clear`）、功能坞「放大到弹窗」（`panel-expand`）、相关面板快捷跳转（`PANEL_RELATED`，复用 `panel` 动作） | `NetLens.UI/PanelWorkbenchPage.cs`<br>`NetLens.UI/WorkspacePanelCatalog.cs` | §26.3.2 |
| `wechat` | 微信与小程序工作台 | 43 | 环境条、四页签（流量 / 小程序包 / 源码 / 关联）、解码侧栏、存储面板、画像对话框、合规门控 | `NetLens.UI/WeChatPage.cs` | §32（§32.1 门控 / §32.9 状态机） |
| `mobile` | 移动端原型（只读子集） | 6 | 移动端顶栏 / 搜索 / 分段筛选 / 更多动作表 / 底部 TabBar / 面板 Sheet | —（客户端无桌面端对应） | §23.1 / §23.5 / §29.7 |
| `sim` | 原型演示控制条（演示外壳，非产品 UI） | 4 | 浏览器外壳顶部「演示控制 · 非产品 UI」条：暂停 / 继续模拟、单步一轮、倍速、重置会话 | —（客户端无桌面端对应） | —（演示约定见 prototype-vs-src.md MOCK-11） |

## 1. 壳层 · 导航 · 窗口 · 主题（`shell`，19 个）

- **承载界面**：外壳栏（平台 / 页面 / 主题 / 强调色）、左侧图标轨、顶栏、命令面板、窗口控件、Toast
- **客户端落点**：`src/NetLens.UI/MainWindow.cs` · `src/NetLens.UI/ShellChrome.cs` · `src/NetLens.UI/UiTheme.cs` · `src/NetLens.UI/UiZoom.cs` · `src/NetLens.UI/CommandPalette.cs`
- **规范锚点**：《UI 设计与交互规范》§26.2 / §27.1 / §30

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `accent` | `js/core/render.js` | `js/core/events.js` |
| `cmdk-close` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `cmdk-open` | `js/pages/desktop.js` | `js/core/actions.js` |
| `cmdk-run` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `dock-close` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `dock-open` | `js/pages/desktop.js` | `js/core/actions.js` |
| `goto-panel` | `js/components/dialogs.js` | `js/core/actions.js` |
| `page` | `js/pages/desktop.js`、`js/pages/mobile.js`、`js/panels/panel-renderers.js`、`js/panels/spec-panels.js`、`netlens-ui-platforms.html` | `js/core/events.js` |
| `panel` | `js/components/workspace-chrome.js`、`js/core/ui-kit.js`、`js/panels/panel-renderers.js`、`js/panels/protocol-panels.js`、`js/panels/spec-panels.js` | `js/core/actions.js` |
| `picker-refresh` | `js/pages/desktop.js` | `js/core/actions.js` |
| `platform` | `netlens-ui-platforms.html` | `js/core/events.js` |
| `pmenu` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `theme` | `netlens-ui-platforms.html` | `js/core/events.js` |
| `toast` | `js/core/ui-kit.js`、`js/panels/panel-renderers.js`、`js/panels/spec-panels.js` | `js/core/events.js` |
| `toggle-picker` | `js/pages/desktop.js` | `js/core/actions.js` |
| `win-close` | `js/pages/desktop.js` | `js/core/actions.js` |
| `win-max` | `js/pages/desktop.js` | `js/core/actions.js` |
| `win-min` | `js/pages/desktop.js` | `js/core/actions.js` |
| `win-restore` | `js/pages/desktop.js` | `js/core/actions.js` |

## 2. 采集控制与通道开关（`capture`，11 个）

- **承载界面**：主工具栏（开始 / 停止 / 挂机 / 重开 / 清空 / 断点 / 捕获过滤）、状态栏服务开关、导入文件
- **客户端落点**：`src/NetLens.UI/CapturePage.cs` · `src/NetLens.UI/TxnWorkbenchPage.cs` · `src/NetLens.UI/CaptureViewModel.cs`
- **规范锚点**：《UI 设计与交互规范》§28.1 / §29.2 / §29.3 / §29.4

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `bpf-preset` | `js/components/dialogs.js`、`js/panels/protocol-panels.js` | `js/core/actions.js` |
| `breakpoint` | `js/components/workspace-chrome.js`、`js/pages/mobile.js` | `js/core/actions.js` |
| `capture-clear` | `js/components/workspace-chrome.js`、`js/pages/mobile.js` | `js/core/actions.js` |
| `capture-pause` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `capture-restart` | `js/components/workspace-chrome.js`、`js/panels/protocol-panels.js` | `js/core/actions.js` |
| `capture-start` | `js/components/workspace-chrome.js`、`js/panels/panel-renderers.js` | `js/core/actions.js` |
| `capture-stop` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `import-file` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `svc-toggle` | `js/pages/desktop.js`、`js/panels/panel-renderers.js` | `js/core/actions.js` |
| `toggle-capture` | `js/pages/mobile.js` | `js/core/events.js` |
| `web-toggle` | `js/panels/spec-panels.js` | `js/core/actions.js` |

## 3. 会话管理（`session`，6 个）

- **承载界面**：会话管理对话框 / 页面（切换 / 新建 / 保存 / 导出 / 导入 / 删除）
- **客户端落点**：`src/NetLens.UI/LibraryPage.cs` · `src/NetLens.UI/MainWindow.cs`
- **规范锚点**：《UI 设计与交互规范》§27.2 / §29.5

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `sess-del` | `js/components/dialogs.js` | `js/core/actions.js` |
| `sess-export-id` | `js/components/dialogs.js` | `js/core/actions.js` |
| `sess-import` | `js/components/dialogs.js` | `js/core/actions.js` |
| `sess-new` | `js/components/dialogs.js` | `js/core/actions.js` |
| `sess-save` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `sess-switch` | `js/components/dialogs.js` | `js/core/actions.js` |

## 4. 对话框 · 配置中心 · 快捷键改键（`dialog`，22 个）

- **承载界面**：捕获配置 / 代理 / 二级代理 / 网卡 / 系统进程 / 会话管理 / 配置中心 / 改键弹窗
- **客户端落点**：`src/NetLens.UI/ConfigPage.cs` · `src/NetLens.UI/AppPickerDialog.cs` · `src/NetLens.UI/LibraryPage.cs` · `src/NetLens.UI/UiShortcutMap.cs`
- **规范锚点**：《UI 设计与交互规范》§27.3 / §28.1 / §30

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `apply-apps` | `js/components/dialogs.js`、`js/pages/desktop.js`、`js/pages/mobile.js` | `js/core/events.js` |
| `cfg-reset` | `js/components/dialogs.js` | `js/core/actions.js` |
| `cfg-save` | `js/components/dialogs.js` | `js/core/actions.js` |
| `cfg-tab` | `js/components/dialogs.js` | `js/core/actions.js` |
| `clear-apps` | `js/pages/desktop.js` | `js/core/events.js` |
| `close-apps` | `js/pages/desktop.js`、`js/pages/mobile.js` | `js/core/events.js` |
| `dialog-close` | `js/components/dialogs.js` | `js/core/actions.js` |
| `dialog-save` | `js/components/dialogs.js` | `js/core/actions.js` |
| `open-dialog` | `js/components/dialogs.js`、`js/components/workspace-chrome.js`、`js/pages/desktop.js`、`js/pages/mobile.js`、`js/panels/protocol-panels.js`、`js/panels/spec-panels.js` | `js/core/actions.js` |
| `open-picker` | `js/panels/spec-panels.js` | `js/core/actions.js` |
| `proc-clear` | `js/components/dialogs.js` | `js/core/actions.js` |
| `proc-group` | `js/components/dialogs.js` | `js/core/actions.js` |
| `proc-refresh` | `js/components/dialogs.js` | `js/core/actions.js` |
| `proc-select-all` | `js/components/dialogs.js` | `js/core/actions.js` |
| `remove-app` | `js/pages/mobile.js` | `js/core/events.js` |
| `shortcut-cancel` | `js/components/dialogs.js` | `js/core/actions.js` |
| `shortcut-rebind` | `js/components/dialogs.js` | `js/core/actions.js` |
| `shortcut-reset` | `js/components/dialogs.js` | `js/core/actions.js` |
| `toggle-app` | `js/components/dialogs.js`、`js/pages/desktop.js` | `js/core/events.js` |
| `upstream-add` | `js/components/dialogs.js` | `js/core/actions.js` |
| `upstream-del` | `js/components/dialogs.js` | `js/core/actions.js` |
| `upstream-toggle` | `js/components/dialogs.js` | `js/core/actions.js` |

## 5. 工作台通用（选中 / 详情 / 导出 / 复制）（`workspace`，6 个）

- **承载界面**：包列表选中与详情面板、导出 HAR / 诊断快照 / 面板文本、复制面板文本
- **客户端落点**：`src/NetLens.UI/CapturePage.cs` · `src/NetLens.UI/TxnWorkbenchPage.cs` · `src/NetLens.UI/LibraryPage.cs` · `src/NetLens.UI/MainWindow.cs`
- **规范锚点**：《UI 设计与交互规范》§26.2 / §29.6

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `close-detail` | `js/pages/desktop.js`、`js/pages/mobile.js`、`js/panels/panel-renderers.js` | `js/core/events.js` |
| `copy-panel-text` | `js/panels/panel-renderers.js`、`js/panels/protocol-panels.js`、`js/panels/spec-panels.js` | `js/core/actions.js` |
| `export-diag` | `js/pages/mobile.js` | `js/core/actions.js` |
| `export-har` | `js/pages/desktop.js`、`js/pages/mobile.js` | `js/core/actions.js` |
| `export-panel-text` | `js/panels/protocol-panels.js`、`js/panels/spec-panels.js` | `js/core/actions.js` |
| `select-packet` | `js/core/ui-kit.js`、`js/pages/desktop.js`、`js/pages/mobile.js`、`js/panels/panel-renderers.js`、`js/panels/protocol-panels.js` | `js/core/events.js` |

## 6. 网卡工作台（easytshark 风格四视图）（`nic`，11 个）

- **承载界面**：左侧选择列表（网卡）、左侧分类导航、过滤表达式、数据包 / 通信会话 / 统计分析 / 进程分析、底部协议解析树与字节面板
- **客户端落点**：`src/NetLens.UI/CapturePage.cs`
- **规范锚点**：《UI 设计与交互规范》§29.6 / §28.1

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `nic-apply` | `js/components/dialogs.js` | `js/core/actions.js` |
| `nic-find` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-flow-open` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-flow-pick` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-inspect-pane` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-inspect-toggle` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-nav` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-pick` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-query-chip` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-query-clear` | `js/pages/desktop.js` | `js/core/actions.js` |
| `nic-select` | `js/components/dialogs.js`、`js/panels/protocol-panels.js` | `js/core/actions.js` |

## 7. 应用 / Web 工作台（请求表四视图）（`txn`，7 个）

- **承载界面**：左侧分类导航、过滤表达式、请求列表 / 应用·域名会话 / 统计分析 / 拦截改写、批量解码、底部请求详情
- **客户端落点**：`src/NetLens.UI/TxnWorkbenchPage.cs`
- **规范锚点**：《UI 设计与交互规范》§29.6 / §28.1

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `txn-batch` | `js/pages/desktop.js` | `js/core/actions.js` |
| `txn-find` | `js/pages/desktop.js` | `js/core/actions.js` |
| `txn-group-pick` | `js/pages/desktop.js` | `js/core/actions.js` |
| `txn-inspect-toggle` | `js/pages/desktop.js` | `js/core/actions.js` |
| `txn-nav` | `js/pages/desktop.js` | `js/core/actions.js` |
| `txn-query-chip` | `js/pages/desktop.js` | `js/core/actions.js` |
| `txn-query-clear` | `js/pages/desktop.js` | `js/core/actions.js` |

## 8. 包详情 · 字节查看器 · 上下文菜单（`packet-view`，22 个）

- **承载界面**：二进制 / 文本查看器（行号、标尺、查找、选区备注、来源切换、颜色带）、右键 / 长按上下文菜单
- **客户端落点**：`src/NetLens.UI/PacketDetailWindow.cs` · `src/NetLens.UI/HexDumpFormatter.cs` · `src/NetLens.UI/HexTextView.cs` · `src/NetLens.UI/ContextMenuView.cs` · `src/NetLens.UI/PacketContextMenu.cs`
- **规范锚点**：《UI 设计与交互规范》§24.1 / §24.2 / §24.3

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `bin-close` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-copy` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-draft` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-find-close` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-find-mode` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-find-next` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-find-open` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-find-prev` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-note-add` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-note-cancel` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-note-jump` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-note-save` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-query` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-save` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-sel-action` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `bin-set` | `js/core/bin-viewer.js` | `js/core/events.js` |
| `ctx-close` | `js/core/context-menu.js` | `js/core/events.js` |
| `ctx-item` | `js/core/context-menu.js` | `js/core/events.js` |
| `hex-byte` | `js/core/packet-bytes.js` | `js/core/events.js` |
| `hex-char` | `js/core/packet-bytes.js` | `js/core/events.js` |
| `open-bin` | `js/core/ui-kit.js`、`js/panels/panel-renderers.js` | `js/core/events.js` |
| `open-menu` | `js/pages/desktop.js`、`js/pages/mobile.js` | `js/core/events.js` |

## 9. 发送器 / HTTP 发送器（`sender`，14 个）

- **承载界面**：TCP / UDP 发送器（方案 / 次数 / 间隔 / 启停）、HTTP 发送器（方法 / URL / 头 / 体 / 次数 / 间隔 / 响应查看）
- **客户端落点**：`src/NetLens.UI/ComposerPanel.cs`
- **规范锚点**：《UI 设计与交互规范》§26.4.5 / §26.4.6

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `http-add` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `http-clear` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `http-resp-copy` | `js/components/dialogs.js` | `js/core/actions.js` |
| `http-response` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `http-send` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `http-stop` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-add` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-add-raw` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-clear` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-del` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-scheme-export` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-scheme-import` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-start` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `sender-stop` | `js/panels/panel-renderers.js` | `js/core/actions.js` |

## 10. 规则面板与拦截改写队列（`rules`，7 个）

- **承载界面**：拦截器 / 修改器 / 回复器 / 重定向 / 转发规则表、拦截队列放行与丢弃
- **客户端落点**：`src/NetLens.UI/RuleShellPanel.cs` · `src/NetLens.UI/RulePanelMapping.cs`
- **规范锚点**：《UI 设计与交互规范》§26.4.3 / §26.4.4 / §26.4.7 / §26.4.9 / §26.4.17

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `queue-drop` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `queue-pass` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `rule-add` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `rule-del` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `rule-io` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `rule-io-in` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `rule-toggle` | `js/panels/panel-renderers.js` | `js/core/actions.js` |

## 11. 工具箱与协议工具（`toolbox`，19 个）

- **承载界面**：协议工具箱（按协议自适应工具）、编解码 / 提取 / 正则 / 进制 / 密码 / 时间戳 / 查找
- **客户端落点**：`src/NetLens.UI/ToolboxPage.cs` · `src/NetLens.UI/HexDumpFormatter.cs`
- **规范锚点**：《UI 设计与交互规范》§26.4.13 / §28.2

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `extract-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `find-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `proto-focus` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `proto-tool` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `proto-tool-copy` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `proto-tool-fill` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `proto-tool-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `pwd-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `radix-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `regex-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-base64` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-base64d` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-copy` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-group` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-tab` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-unzip` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `tool-zip` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `ts-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |

## 12. 分析类面板（解码 / 比对 / 取值 / 统计 / 日志）（`panels-analyze`，14 个）

- **承载界面**：解码器、封包比对、取值器、流量统计、运行日志
- **客户端落点**：`src/NetLens.UI/DecoderPanel.cs` · `src/NetLens.UI/ComparePanel.cs` · `src/NetLens.UI/ValuesPanel.cs` · `src/NetLens.UI/LogPanel.cs` · `src/NetLens.UI/PanelWorkbenchPage.cs`
- **规范锚点**：《UI 设计与交互规范》§26.4.8 / §26.4.10 / §26.4.11 / §26.4.12 / §26.4.14

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `compare-hide` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `compare-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `compare-swap` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `decoder-pick` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `decoder-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `log-clear` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `log-export` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `stats-off` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `stats-reset` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `value-add` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `value-del` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `value-eval` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `value-io` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `value-pick` | `js/panels/panel-renderers.js` | `js/core/actions.js` |

## 13. 本地服务与自动化（API / MCP / WebHook / 转发器）（`services`，5 个）

- **承载界面**：API 与中控、MCP、WebHook、转发器面板
- **客户端落点**：`src/NetLens.UI/ApiPanel.cs` · `src/NetLens.UI/McpPanel.cs` · `src/NetLens.UI/WebHookPanel.cs` · `src/NetLens.UI/ForwarderPanel.cs`
- **规范锚点**：《UI 设计与交互规范》§26.4.15 / §26.4.16 / §26.4.17 / §26.4.18

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `api-token` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `fwd-test` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `mcp-copy` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `webhook-restore` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `webhook-test` | `js/panels/panel-renderers.js` | `js/core/actions.js` |

## 14. 面板内容件（指标条 / 双栏 / 清单 / 代码块 / 字段校验 / 易用性）（`panels-content`，15 个）

- **承载界面**：弹窗面板的内容型交互：追踪流（选流 / 复制重组）、代码生成（语言页签 / 来源请求 / 复制）、批量重放（方案切换 / 启停）、编辑封包（字段校验 / 发送 / 恢复）、Mock 服务器（服务开关 / 规则增删启停）；以及声明式面板的指标条与操作入口（左清单选中项：`follow-pick` / `codegen-pick` / `replay-pick` / `value-pick` / `decoder-pick`）；面板易用性：双栏左清单过滤（`data-role="dp-filter"` 写 `state.dpQuery`，空态「清除过滤」`panel-filter-clear`）、功能坞「放大到弹窗」（`panel-expand`）、相关面板快捷跳转（`PANEL_RELATED`，复用 `panel` 动作）
- **客户端落点**：`src/NetLens.UI/PanelWorkbenchPage.cs` · `src/NetLens.UI/WorkspacePanelCatalog.cs`
- **规范锚点**：《UI 设计与交互规范》§26.3.2

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `codegen-copy` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `codegen-pick` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `edit-reset` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `edit-send` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `follow-copy` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `follow-pick` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `mock-add` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `mock-del` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `mock-svc` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `mock-toggle` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `panel-expand` | `js/components/workspace-chrome.js` | `js/core/actions.js` |
| `panel-filter-clear` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `replay-pick` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `replay-run` | `js/panels/panel-renderers.js` | `js/core/actions.js` |
| `replay-stop` | `js/panels/panel-renderers.js` | `js/core/actions.js` |

## 15. 微信与小程序工作台（`wechat`，43 个）

- **承载界面**：环境条、四页签（流量 / 小程序包 / 源码 / 关联）、解码侧栏、存储面板、画像对话框、合规门控
- **客户端落点**：`src/NetLens.UI/WeChatPage.cs`
- **规范锚点**：《UI 设计与交互规范》§32（§32.1 门控 / §32.9 状态机）

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `wx-appid-save` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-cache-clear` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-capture` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-compare-close` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-compare-open` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-compare-with` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-consent-agree` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-consent-cancel` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-copy` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-decode-view` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-delete-open` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-diff-jump` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-discover` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-enable` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-export` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-file-pick` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-flow-kind` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-flow-pick` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-import-dir` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-import-file` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-include-unchanged` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-keylog` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-link-open` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-link-run` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-noop` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-pkg-pick` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-profile-apply` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-profile-close` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-profile-open` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-profile-validate` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-refresh` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-retention-save` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-risk-jump` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-source-mode` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-storage-close` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-storage-del` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-storage-del-cancel` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-storage-del-confirm` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-storage-goto-import` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-storage-open` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-tab` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-unpack` | `js/pages/wechat.js` | `js/pages/wechat.js` |
| `wx-unpack-cancel` | `js/pages/wechat.js` | `js/pages/wechat.js` |

## 16. 移动端原型（只读子集）（`mobile`，6 个）

- **承载界面**：移动端顶栏 / 搜索 / 分段筛选 / 更多动作表 / 底部 TabBar / 面板 Sheet
- **客户端落点**：—；客户端当前桌面宿主不含移动端 UI；移动端接入形态见 §23.1、§23.5 与 §29.7
- **规范锚点**：《UI 设计与交互规范》§23.1 / §23.5 / §29.7

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `m-more` | `js/pages/mobile.js` | `js/core/actions.js` |
| `m-more-close` | `js/pages/mobile.js` | `js/core/actions.js` |
| `m-owner` | `js/pages/mobile.js` | `js/core/actions.js` |
| `m-search` | `js/pages/mobile.js` | `js/core/actions.js` |
| `mobile-panel` | `js/pages/mobile.js` | `js/core/actions.js` |
| `mobile-panel-close` | `js/pages/mobile.js` | `js/core/actions.js` |

## 17. 原型演示控制条（演示外壳，非产品 UI）（`sim`，4 个）

- **承载界面**：浏览器外壳顶部「演示控制 · 非产品 UI」条：暂停 / 继续模拟、单步一轮、倍速、重置会话
- **客户端落点**：—；非产品 UI：只存在于 docs/ui-prototype 的演示外壳（MOCK-02 / MOCK-11），实现客户端时不要照搬；真实采集启停见 capture 域与 §28.1，客户端没有「演示倍速 / 重置快照」控件
- **规范锚点**：《UI 设计与交互规范》—（演示约定见 prototype-vs-src.md MOCK-11）

| `data-act` | 原型出现位置 | 原型处理器 |
|---|---|---|
| `sim-reset` | `netlens-ui-platforms.html` | `js/core/actions.js` |
| `sim-speed` | `netlens-ui-platforms.html` | `js/core/actions.js` |
| `sim-step` | `netlens-ui-platforms.html` | `js/core/actions.js` |
| `sim-toggle` | `netlens-ui-platforms.html` | `js/core/actions.js` |
