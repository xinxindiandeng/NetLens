---
layer: description
role: 反误判对照表（原型模拟 ≠ 客户端实现）
normative: true
read_before: 动手写 src/NetLens.UI 之前必读
prototype: docs/ui-prototype（UI 演示层，v3.26）
---

# 原型 vs 客户端（`docs/ui-spec/prototype-vs-src.md`）

> 目的：**防止把 `docs/ui-prototype` 的浏览器模拟代码当成客户端实现要求**。
> 每条以 `MOCK-nn` 为稳定 ID（`manifest.json` 的 `forbidden` 有同源清单）。写 `src/NetLens.UI` 前先从头扫一遍；遇到拿不准的原型代码按 §判断准则 处理。

## 判断准则（30 秒版）

| 原型里看到 | 判定 | 正确做法 |
|---|---|---|
| 改全局 `state.*` / 数组 `push` / `splice` / `filter` | 演示状态 | 对应 ViewModel 属性 + 服务用例；状态来源单一（SSOT） |
| `js/data/*.js` 的常量数组 / 生成器（`genNicSeed`、`WX_FLOW`、`RULE_DB` …） | 演示数据 | 真实数据来自会话库与服务；只有「结构形状 / 列名 / 字段名」可参考 |
| `setTimeout` / `setInterval` / 假延迟 / 固定耗时 | 模拟异步 | `async/await` + `CancellationToken`；耗时来自真实操作 |
| `toast('…')` 后没有别的副作用 | 原型占位 | 必须有用例 / 服务调用；Toast 只是反馈 |
| `localStorage` | 演示持久化 | `SettingsService` / `ISettingsStore` |
| `render()` 全量重绘、`data-act` 事件委托、`document.querySelector` | 浏览器渲染机制 | C# 命令绑定 + 控件树增量更新 |
| `state.panelDialog` / `openPanel(id)` 把复杂面板塞进模态弹窗 | 原型承载面分流（演示外壳） | 面板放置（`WorkspacePanelPlacement`：`Dock` / `ToolWindow` / `MobileSheet`）+ 路由；见 `MOCK-12` |
| CSS 的 px / 圆角 / 字体 / `body.style.zoom` | 视觉演示 | 设计令牌 `design/tokens/platform-tokens.json` + Avalonia 布局 + `UiZoom` |
| 文案（按钮名、提示、空态、表头、面板名） | **可复用** | 原样作为 UI 文案；但错误码 / 校验规则以规范与 src 为准 |
| `js/pages/spec.js` 右侧「设计规范」面板 / 顶部 `shell-bar` / 演示控制条（`sim-*`） | 原型工具外壳 | 不是产品 UI，不要实现（见 MOCK-09 / MOCK-11） |

---

## MOCK-01 演示数据（`js/data/*.js`）

| 项 | 内容 |
|---|---|
| 原型位置 | `js/data/packets.js`（`SEED_PACKETS` / `genNicSeed` / `APPS` / `METRICS`）、`js/data/wechat.js`（`WX_FLOW` / `WX_PACKAGES` / `WX_FILES`）、`js/data/panel-data.js`（`RULE_DB` / `SENDER` / `LOG` / `REPLAY_SCHEMES` / `MOCK_RULES` / `MOCK_CFG` / `EDIT_CFG` …）、`js/data/tokens.js` 展示副本 |
| 原型在做什么 | 用确定性伪随机生成器铺出 215 个网卡包（203 个客户端方向 + 12 个服务端回程）、48 个 Web 事务、111 个应用包、15 条微信流量等演示数据 |
| 为什么不照搬 | 这些不是数据模型 / 接口契约 / 数据库 schema；数量、字段名、示例值都只为演示 |
| 客户端落点 | 数据来自会话库（SQLite `packets` 表）与各服务用例；UI 读 `TrafficQueryService` / `CaptureViewModel` 等；表列与字段语义以服务 DTO 为准 |
| 规范锚点 | §29.6（三通道数据面）· 架构文档 §21（持久化） |

## MOCK-02 模拟抓包引擎（`js/core/capture-engine.js`）

| 项 | 内容 |
|---|---|
| 原型位置 | `js/core/capture-engine.js`、`js/data/capture.js`（`CHANNELS` 采集标志） |
| 原型在做什么 | `setInterval` 每轮按通道追加 1–3 个演示包，时间接续、概率产出 `blocked` / `modified`；没有真实抓包、归并、归属 |
| 为什么不照搬 | 真实采集涉及驱动 / 权限 / 环形缓冲 / 时间归并 / 归属 / 回压，不是定时器能替代的 |
| 客户端落点 | `ICaptureService` / `CaptureEngine`（WinDivert、AF_PACKET、BPF、代理）+ `TimestampMerger`；UI 订阅包流并分页读取 |
| 规范锚点 | §28.1（双模式抓包）· 架构文档 §16（调度）· §18（共享内存环） |

## MOCK-03 内存全局状态（`state` / `PACKETS` / `CHANNELS`）

| 项 | 内容 |
|---|---|
| 原型位置 | `js/core/state.js`（`state`）、`js/data/packets.js`（`PACKETS`、`SESSIONS`）、`js/core/actions.js`（`PACKETS.push(...)`） |
| 原型在做什么 | 单页应用用全局可变对象保存全部界面与数据状态，刷新后除两项 localStorage 外全部还原 |
| 为什么不照搬 | 客户端不允许全局可变 UI 状态；数据状态必须有唯一来源与生命周期 |
| 客户端落点 | `XxxViewModel : ObservableObject` + `BatchObservableCollection`（30 Hz 批量刷新）+ 用例 / 服务写库；页面级状态归 ViewModel，全局状态归 `ShellViewModel` / 服务 |
| 规范锚点 | §30（MVVM 与界面服务）· 架构文档 §15（SSOT） |

## MOCK-04 只弹提示的按钮（`toast(...)` 闭环）

| 项 | 内容 |
|---|---|
| 原型位置 | `js/core/actions.js`：多数 `case` 只改 `state` + `toast(...)` + `render()`；如 `webhook-test`、`fwd-test`、`log-export`、`decoder-run` 等 |
| 原型在做什么 | 原型没有后端，用 Toast 文案表示「这件事会发生」 |
| 为什么不照搬 | 真实功能必须有副作用（请求、落库、状态变更、错误路径）；只弹提示的按钮等于假功能 |
| 客户端落点 | 命令 → 用例 → 服务；成功 / 失败都写状态与提示；错误路径按事件码（如 `WKS-2002`、`MEM-3002`、`CFG-2001`）给可操作文案；历史消息进日志面板 |
| 规范锚点 | §26.8 / §27.7（失败、降级与事件码）· §30 |

## MOCK-05 `localStorage` 持久化

| 项 | 内容 |
|---|---|
| 原型位置 | `js/core/state.js`（`netlens.cmdRecent.v1`）、`js/data/shortcuts.js`（`netlens.uiShortcuts.v1`） |
| 原型在做什么 | 用浏览器存储模拟「重开还在」 |
| 为什么不照搬 | 桌面端无 localStorage；配置要进统一设置存储并带版本 / 损坏容错 |
| 客户端落点 | `SettingsService` / `ISettingsStore`（UI 首选项：快捷键覆盖、命令面板最近使用、外观、缩放）；损坏时按默认启动且不覆盖原文件 |
| 规范锚点 | §27.3（配置中心）· 架构文档 §20 |

## MOCK-06 定时器与假延迟（`setTimeout` / `Date.now`）

| 项 | 内容 |
|---|---|
| 原型位置 | `js/core/actions.js`（发送器 `setTimeout(..., 700)` 后追加包 / 出响应；批量重放 `replay-run` 每 300 ms 推进一次进度并在完成时追加发送包）、`render.js`（Toast 4 秒移除）、各 `clockNow()` |
| 原型在做什么 | 模拟发送耗时 / 提示消失 / 时钟 |
| 为什么不照搬 | 真实耗时来自网络与磁盘；UI 不做 > 100 ms 同步工作，长任务必须可取消 |
| 客户端落点 | `async/await` + `CancellationTokenSource`；进度与取消走 UI 服务；时间为可注入时钟（测试可替身） |
| 规范锚点 | §30（ViewModel 规范）· 编程规范 §12.6 |

## MOCK-07 浏览器选择器与全量重渲染

| 项 | 内容 |
|---|---|
| 原型位置 | 所有 `data-act="…"`、`data-field="…"`、`data-role="…"`、`data-scroll="…"`、`document.querySelector('#stage').innerHTML = …` |
| 原型在做什么 | 事件委托 + 整页重绘 + 手写焦点 / 滚动恢复 |
| 为什么不照搬 | `data-*` 只是原型的 DOM 钩子，不是客户端 API；`data-field` 路径也不是配置键名 |
| 客户端落点 | `RelayCommand` / `AsyncCommand`；`ObservableObject` 属性绑定；焦点 / 滚动由控件树天然保持；选择器仅用于在 `actions.md` / `fields.md` 中定位原型。**不要为对齐 `data-act` 新增无意义的 C# 标识符** |
| 规范锚点 | §30（MVVM）· §31 |

## MOCK-08 CSS 尺寸与整页缩放

| 项 | 内容 |
|---|---|
| 原型位置 | `css/*.css`（px 行高 / 圆角 / 断点）、`js/core/render.js`（`document.body.style.zoom = state.zoom`） |
| 原型在做什么 | 用 CSS 变量与 px 值模拟六端视觉；用 CSS zoom 模拟缩放 |
| 为什么不照搬 | 桌面端布局由 Avalonia 面板与令牌决定；px 断点、字体族、阴影都是浏览器侧近似 |
| 客户端落点 | `design/tokens/platform-tokens.json` → `UiTheme.cs`；平台密度 / 圆角 / 字体走令牌绑定；缩放进 `UiZoom.cs`（与原型同一组 6 档） |
| 规范锚点 | §23.6（跨平台 UI 设计系统）· 编程规范 §19.1（禁硬编码颜色与字号） |

## MOCK-09 原型工具外壳与「设计规范」面板

| 项 | 内容 |
|---|---|
| 原型位置 | `netlens-ui-platforms.html` 的 `shell-bar`（平台切换、页面切换、主题按钮、强调色色点）与 `sim-bar` 演示控制条；`js/pages/spec.js` `renderSpec`、`renderContrast`；面板内 `dp-hint` 提示文案 |
| 原型在做什么 | 给评审者切换六端 / 五页 / 主题与查看对比度的演示控制台 |
| 为什么不照搬 | 它们不属于产品界面；`dp-hint` 只是原型注释，不是规范条款 |
| 客户端落点 | 不实现。对应的产品入口是：顶栏图标轨、主题设置在配置中心「外观与交互」、令牌自检在 `tests/contrast.check.js` |
| 规范锚点 | §23.7（UI 参考原型定位） |

## MOCK-10 令牌副本与状态色

| 项 | 内容 |
|---|---|
| 原型位置 | `js/data/tokens.js`（`TOKENS` / `ACCENT_PRESETS` / `STATUS`）、`css/*.css` 的 `--tk-*` 变量 |
| 原型在做什么 | 展示从 `design/tokens/platform-tokens.json` 复制出来的令牌与 7 档强调色 |
| 为什么不照搬 | 副本可能滞后；唯一来源是 JSON |
| 客户端落点 | `design/tokens/platform-tokens.json`（唯一来源）→ `UiTheme` / 主题服务；副本一致性由原型 `tests/contrast.check.js` 校验 |
| 规范锚点 | §23.6 · UI 规范 v3.132（令牌 AA 校正） |

## MOCK-11 TCP 序列表模拟与演示控制条（`js/data/tcp-seq.js` / `sim-*`）

| 项 | 内容 |
|---|---|
| 原型位置 | `js/data/tcp-seq.js`（`tcpFlowInfo` / `tcpSeqRows` / `tcpSeqSummary`）、`js/core/ui-kit.js`（`tcpSeqViewOf` / `tcpSeqRowOf` / `tcpSeqTable`）、`js/core/actions.js`（`sim-toggle` / `sim-step` / `sim-speed` / `sim-reset`）、`js/core/capture-engine.js`（`engineSetSpeed` / `engineCycleSpeed` / `engineResetSession` / `restartCapture`）、`js/data/panel-data.js`（`SESSION_BASE` 初始快照） |
| 原型在做什么 | ① 序列表：按端点对归流，每方向首包相对序号 = 0、相对确认号 = 反方向已连续收到的字节数；重传（7%）、乱序（7%）、零窗口（4%）由 FNV-1a 哈希规则确定性生成，补缺口 / 窗口更新按当前状态推进；② 演示控制条：暂停 / 继续模拟、单步一轮（`engineStep(true)` 忽略暂停开关手动推进）、倍速 1× / 2× / 4× / 0.5×（改 `setInterval` 间隔 800 / 400 / 200 / 1600 ms）、重置会话（用 `SESSION_BASE` 克隆覆盖当前会话并清模拟统计） |
| 为什么不照搬 | 相对序号不是真实序列号，重传 / 乱序不是重组器判定，仅用于演示「序列表怎么读」；单步 / 倍速 / 重置快照是浏览器内存操作，产品里没有对应控件与语义；`SESSION_BASE` 是「刷新即还原」的另一形态，不是会话持久化 |
| 客户端落点 | 数据：协议树解析真实 `seq` / `ack` / `win` / `flags`（§23 协议树；工具箱「序列号分析」取同一解析结果），重传 / 乱序由 `TcpReassembler`（抓包内核，§21）判定，序列表只是解析结果的表格视图（`PacketDetailWindow` / 底部协议树面板，§24.1 / §29.6）；采集：开始 / 停止 / 重开走 `ICaptureService` / `CaptureEngine`（§28.1），不存在「演示倍速」「单步一轮」「重置快照」；「重新开始」语义 = 清空当前会话并继续采集，历史会话只读 |
| 规范锚点 | §23（协议树）· §24.1（包详情）· §28.1（采集控制）· §29.6（三通道工作台） |

## MOCK-12 面板弹窗（`state.panelDialog` / `openPanel`）

| 项 | 内容 |
|---|---|
| 原型位置 | `js/data/panel-data.js`（`PANEL_SURFACE_DIALOG` / `PANEL_BY_ID[].surface` / `dockPanels` / `openPanel`）、`js/components/dialogs.js`（`renderPanelDialog`）、`js/core/state.js`（`panelDialog`）、`js/core/actions.js`（`panel` / `goto-panel` / `dialog-close`）、`js/components/workspace-chrome.js`（功能坞页签只列 `dockPanels()`、工具菜单 `.pm-tag`「弹窗」徽标） |
| 原型在做什么 | 把 63 个演示面板按承载面分成 34 个功能坞面板（`surface:'dock'`）与 29 个复杂面板（`surface:'dialog'`）；点复杂面板时不进右侧功能坞，而是写入 `state.panelDialog` 并在 `renderDialogs` 里复用 `renderPanelBody(id)` 渲染一层模态弹窗；`state.panelDialog` 与普通对话框 `state.dialog` 互斥，Esc / 遮罩 / `dialog-close` 逐层关闭 |
| 为什么不照搬 | `state.panelDialog` / `openPanel(id)` / `PANEL_SURFACE_DIALOG` 是原型「单页 + 全局 state + 全量重绘」的承载面演示手法，不是客户端 API；弹窗的 920 px 宽度与 `z-index: 21` 是浏览器布局近似；**「该进功能坞还是弹窗」的分类是契约**（`panels.md` 承载面列 / §26.3.1），具体承载控件由客户端决定 |
| 客户端落点 | 面板放置走 `WorkspacePanelPlacement`（`Dock` / `Primary` / `ToolWindow` / `MobileSheet`，`src/NetLens.Kernel/Workspaces/WorkspacePanel.cs`）+ `WorkspacePanelCatalog.cs` 的 `Placement` 参数；`PanelWorkbenchPage.cs` / `PanelWorkbenchViewModel.cs` 按 `Placement` 把复杂面板路由到对话框窗口 / 工具窗宿主（窗口栈与 `IDialogService` 扩展，现仅 `ConfirmAsync` / `AlertAsync`）；关闭走窗口命令与路由返回，不手工维护 `panelDialog` 字段；移动端按 `MobileAvailable` 走全屏 Sheet |
| 规范锚点 | §26.3.1（面板承载面：功能坞 vs 弹窗）· §26.3.2（面板内容结构：指标条 / 双栏 / 清单 / 代码块 / 校验）· §26.3（面板注册 / `WorkspacePanelPlacement`）· §30（MVVM 与界面服务） |

> 内容结构与易用性（v3.24 → v3.26）：`kpiRow` / `dpCols` / `dpItem` 与 7 个双栏弹窗面板（`follow` / `codegen` / `editpkt` / `replay` / `mockserver` / `values` / `decoder`）的「左清单 + 右主体」是表现层结构，可按 §26.3.2 组织客户端视图；v3.25 补齐三通道全部面板的指标卡（2–4 个）与来源 / 说明卡 `.dp-card`；v3.26 的清单过滤（`dpFilter` / `state.dpQuery`）、空状态（`dpEmpty`）、相关面板（`PANEL_RELATED` / `relatedPanels`）、功能坞放大（`panel-expand`）与 HTTP 实时校验（`parseHttpInputs`）同样是表现层交互，客户端按 §26.3.2「易用性增强」以 ViewModel 过滤属性、空态模板、路由跳转、对话框宿主与真实校验器实现，不照抄原型 state。其中的演示数据（`REPLAY_SCHEMES` / `MOCK_RULES` / `MOCK_CFG` / `EDIT_CFG` / `PANEL_RELATED`）与 `state.followFlow` / `codegenLang` / `codegenSeq` / `replaySel` / `replayRun` / `dpQuery` 仍属 `MOCK-01` / `MOCK-06`，以真实服务用例与可取消任务替代。

---

## 可以照抄的白名单（表现层事实）

| 类别 | 例子 | 备注 |
|---|---|---|
| 可见文案 | 按钮标签、空态提示、章节标题、对话框标题、校验失败文案 | 文案要抄对；错误码 / 行为规则以规范与 `src` 为准 |
| 结构与顺序 | 面板名与分组（`panels.md`）、表列名与顺序、工具栏按钮顺序、页签顺序 | 布局尺寸不抄 |
| 快捷键默认表 | 8 条命令 Id / 默认键 / 顺序（`global.md` §4） | 与 `UiShortcutMap.cs` 同源 |
| 色彩令牌值 | `design/tokens/platform-tokens.json` 的最终值 | 经 JSON 读取，不从 CSS / JS 抄 |
| 强调色预设 | 7 档 id 与名称（`blue` / `indigo` / `teal` / `amber` / `rose` / `violet` + 平台默认） | 色值以令牌 JSON 为准 |
| 缩放档位 | `0.8 / 0.9 / 1.0 / 1.1 / 1.25 / 1.5` | `UiZoom.cs` 同值 |
| 面板承载面分类 | `panels.md`「承载面」列（`dock` / `dialog`）与「复杂面板 · 弹窗」「弹窗」徽标文案 | 分类与文案可复用；弹窗布局尺寸不抄 |

## PR 前 6 问（自查）

1. 我改的 `src/NetLens.UI` 代码，有没有哪一行是直接从 `docs/ui-prototype/js/**` 翻译过来的（`state` / `PACKETS` / `setTimeout` / `localStorage`）？→ 有则按对应 `MOCK-nn` 改为服务 / 用例落点。
2. 我新加的按钮 / 菜单项，在 `actions.md` 里能查到所属域与客户端落点吗？属性能落到用例吗？
3. 我引用的面板 / 页面名，在 `panels.md` / `screens.md` 里是否一致（含原型没有但客户端已注册的 6 个面板）？
4. 我用到的颜色 / 字号 / 圆角 / 行高，是否来自令牌而不是原型 CSS 的 px？
5. 我改了原型的 `data-act` / `data-field` / `PANEL_DEFS` / 对话框吗？→ 跑了 `node tools/ui-spec.js` 吗？
6. 规范与原型不一致时，我是否按规范实现并在提交说明里写明差异？
