---
layer: description
role: 客户端 UI 实现契约（入口，先读本文件）
normative: true
applies_to: src/NetLens.UI（Avalonia 客户端）
prototype_version: 3.26
index: manifest.json
---

# NetLens UI 描述层（`docs/ui-spec`）

> 给「要写 / 改客户端 UI 的模型与人」的**读取入口**。先读本文件，再按任务跳到对应文件。
> 一句话：**UI 在 `docs/ui-prototype`，说法（契约）在 `docs/ui-spec`，实现看 `src/NetLens.UI`**；三者不要混着读。

## 1. 为什么拆成「UI 层」与「描述层」

`docs/ui-prototype` 是浏览器里跑得起来的**视觉与交互演示**：它用全局 `state`、`SEED_PACKETS`、`setInterval`、`localStorage`、`toast()` 模拟整个产品。
它回答「长什么样、点起来什么感觉」，**不回答**「客户端该怎么实现」（也没有后端、没有持久化、没有采集）。

以前实现客户端 UI 时直接读原型 JS，会出现两类误判：

| 误判 | 表现 | 现在怎么防 |
|---|---|---|
| 把模拟当契约 | 把 `PACKETS.push` / `setTimeout` 模拟抓包 / `localStorage` 翻译成 C#；把演示数据当数据模型 | `prototype-vs-src.md` 逐条列出 `MOCK-01…MOCK-12`；原型每个文件头有「原型模拟层 · 非规范」banner |
| 把目录当全集 | 只看原型 63 个演示面板，漏掉客户端已注册但原型没画的 6 个面板；或把原型「仅提示」的按钮当真需求 | `panels.md` 给「原型面板 ↔ 客户端面板」映射与「客户端有、原型无」清单；`actions.md` 给每个 `data-act` 的客户端落点 |

## 2. 三层分工与权威顺序

| 优先级 | 路径 | 层 | 回答的问题 | 怎么用 |
|---|---|---|---|---|
| 1 | `docs/UI设计与交互规范-v3.8.md` | 规范正文 | 规则、不变量、事件码、验收条款（§23 / §24 / §26–§32） | 有争议时**以它为准** |
| 2 | `docs/ui-spec/`（本目录） | **描述层（契约）** | 有哪些页面 / 面板 / 按钮 / 字段；各自落在哪个客户端文件；哪些东西禁止照搬 | 实现前的索引与对照表 |
| 3 | `src/NetLens.UI/` | 现状实现 | 现在长什么样、改哪个类 | 实现基线；与规范冲突时按规范改代码 |
| 4 | `docs/ui-prototype/` | UI 演示层 | 视觉、布局、交互手感（只在浏览器里） | **只读参考**；mock 逻辑禁止照搬 |

```
要改客户端 UI
  ├─ ① 规范条款（为什么 / 约束 / 验收）      → docs/UI设计与交互规范-v3.8.md
  ├─ ② 界面契约（页面 / 面板 / 按钮 / 字段）  → docs/ui-spec/  ← 先读这里
  ├─ ③ 现状实现（改哪个 .cs）                 → src/NetLens.UI/
  └─ ④ 视觉与交互（点一下看效果）             → docs/ui-prototype/netlens-ui-platforms.html
```

## 3. 按任务读（最短路径）

| 我要做的事 | 按这个顺序读 |
|---|---|
| 新建 / 改造一个页面 | 本文件 → `screens.md` 对应 `SCR-*` 小节（区域表 + 按钮 + 状态）→ `panels.md` 涉及的面板 → `global.md`（壳层 / 快捷键 / Toast）→ 对应 `src/NetLens.UI/*.cs` |
| 加 / 改一个按钮或菜单项 | `screens.md` 找到所在区域 → `actions.md` 按 `data-act` 查域 → 域头的「客户端落点 / 规范锚点」→ 读该 `src` 文件实现；先看 `prototype-vs-src.md` 确认不照搬模拟 |
| 新增 / 调整工作台面板 | `panels.md`（原型 `PANEL_DEFS` → `WorkspacePanelCatalog`；含「承载面」列）→ `src/NetLens.UI/WorkspacePanelCatalog.cs` → `PanelWorkbenchPage.cs` 分发 `switch` |
| 判断面板用右侧功能坞还是弹窗 | `panels.md`「承载面」列（`dock` / `dialog`）→ 规范 §26.3.1 → `global.md` §7「面板弹窗」→ `global.md` §10 落点（`WorkspacePanelPlacement` / `PanelWorkbenchPage.cs`） |
| 设计面板内容层次（指标条 / 双栏 / 清单 / 代码块 / 校验） | 规范 §26.3.2 → `global.md` §7「面板内容件」→ `panels.md` 对应面板小节 → 原型 `js/panels/panel-renderers.js`（弹窗内容）与 `js/panels/spec-panels.js`（声明式面板） |
| 改快捷键 / 命令面板 / Toast / 缩放 | `global.md`（§4–§8）→ `src/NetLens.UI/UiShortcutMap.cs` / `CommandPalette.cs` / `MainWindow.cs` / `UiZoom.cs` |
| 改主题、强调色、设计令牌 | `global.md`（§3）→ 令牌唯一来源 `design/tokens/platform-tokens.json`（不要抄 `js/data/tokens.js`） |
| 改表单字段与校验文案 | `fields.md` 看原型字段路径与所在面板 → `src/NetLens.UI/ConfigPage.cs` / `ComposerPanel.cs` 的真实校验与默认值 |
| 对照原型看效果 / 复现交互 | 打开 `docs/ui-prototype/netlens-ui-platforms.html`（桌面 `?platform=windows&page=workspace`、应用 `page=apps`、Web `page=web`、诊断 `page=diag`、微信 `page=wechat`；移动 `?platform=android`） |
| 查某版原型改了什么 | `changelog.md`（v3.10–v3.26 的原型 UI 变更；v3.21 起从入口 HTML 注释迁出，之后逐版追加） |
| 想直接在浏览器里看动态演示 / TCP 序列表 | 打开原型：顶部「演示控制 · 非产品 UI」条（暂停 / 单步一轮 / 倍速 / 重置会话）；选中 TCP 包后，详情 / 右坞 / 移动抽屉 / 网卡底部面板「序列表」页签给出相对 Seq / Ack 与重传 · 乱序 · 零窗口标记（模拟规则见 `MOCK-11`，**不照搬**） |

## 4. 文件清单

| 文件 | 性质 | 内容 | 何时读 |
|---|---|---|---|
| `README.md` | 手写 · **入口** | 本文件：权威顺序、读法、红线、维护 | 每次先读 |
| `manifest.json` | **生成**（勿手改） | 机器可读清单：`screens / dialogs / panels / actionSections / actions / fields / forbidden / counts` | 需要按 ID 精确查 / 脚本处理时 |
| `screens.md` | 手写 | 6 个界面契约：`SCR-WORKSPACE` / `SCR-APPS` / `SCR-WEB` / `SCR-DIAG` / `SCR-WECHAT` / `SCR-MOBILE`（区域表、关键动作、状态、客户端落点、防误判） | 做页面时 |
| `global.md` | 手写 | 壳层、平台矩阵、主题/缩放、快捷键、命令面板、Toast、9 个固定对话框（`DLG-*`）+ 面板弹窗（`panel-dlg`，§26.3.1）+ 面板内容件（指标条 / 双栏 / 清单 / 代码块 / 校验，§26.3.2） | 做壳层、全局交互、面板承载面与面板内容时 |
| `panels.md` | **生成**（勿手改） | 原型 63 面板 → 通道 / 分组 / **承载面（`dock` / `dialog`）** / 移动端 / 客户端对应；客户端已注册但原型无同名面板的 6 个 | 做面板时 |
| `actions.md` | **生成**（勿手改） | 231 个 `data-act` → 17 个动作域 → 触发位置 / 原型处理器 / 客户端落点 / 规范锚点 | 做按钮时 |
| `fields.md` | **生成**（勿手改） | 69 个 `data-field` → 原型表单根对象 / 出现位置 | 做表单时 |
| `prototype-vs-src.md` | 手写 | 反误判对照：`MOCK-01…MOCK-12`（原型里禁止照搬的东西 → 客户端正确落点）+ 可以照抄的白名单 | 准备动手写 C# 前 |
| `changelog.md` | 迁移 | 原型 UI 层版本变更记录（v3.10–v3.26）；v3.21 起原样迁自入口 HTML 头注释，v3.22+ 逐版追加 | 查原型版本差异时 |

> 生成物由 `node tools/ui-spec.js` 从原型 + `tools/ui-spec.js` 内的映射表重建；手写文件改了 ID / 锚点后要跑 `node tools/ui-spec.js --check`。

## 5. ID 约定（grep 用）

| 前缀 | 含义 | 示例 | 定义位置 |
|---|---|---|---|
| `SCR-*` / 锚点 `scr-*` | 界面（页面 / 形态） | `SCR-WORKSPACE` → `<a id="scr-workspace"></a>` | `screens.md`、`manifest.json` |
| `DLG-*` / 锚点 `dlg-*` | 对话框 | `DLG-CONFIG` → `<a id="dlg-config"></a>` | `global.md`、`manifest.json` |
| `PNL`（即面板 id） | 工作台面板 | `composer`、`http`（客户端 `http-composer`） | `panels.md`、`manifest.json` |
| `data-act` 值 | 原型按钮动作（也是 `actions.md` 行键） | `capture-start`、`wx-tab` | `actions.md`、`manifest.json` |
| `data-field` 值 | 原型表单字段（也是 `fields.md` 行键） | `http.count`、`nic.bpf` | `fields.md`、`manifest.json` |
| `MOCK-*` | 禁止照搬的原型模拟模式 | `MOCK-03` | `prototype-vs-src.md`、`manifest.json` |

> 面板承载面：`panels.md`「承载面」列标 `功能坞（dock）` / `弹窗（dialog）`（原型 63 面板 = 34 功能坞 + 29 弹窗，规则见规范 §26.3.1）；`manifest.json` 的 `counts.dockPanels` / `counts.dialogPanels` 与 `panels[].surface` 同源。
>
> 计数口径：`data-act` 合计 **231** 个（原型 `js/**` 225 个 + HTML 外壳 6 个：`platform` / `theme` 与演示控制条 `sim-toggle` / `sim-step` / `sim-speed` / `sim-reset`）；`js/**` 的 225 个里有 5 个由 `dpItem(on, '<act>', …)` 辅助函数生成（`follow-pick` / `codegen-pick` / `replay-pick` / `value-pick` / `decoder-pick`，见 `tools/ui-spec.js` 的 v3.25 提取规则），`docs/ui-prototype/tests/buttons.check.js` 只扫字面量 `data-act="…"`，报 220 个，两者不矛盾。`manifest.json` 的 `counts` 以 231 为准。`data-field` 合计 **69** 个（v3.24 新增 `edit.*` ×3 与 `mock.port`）。

## 6. 防误判红线（实现客户端 UI 时必须遵守）

1. **原型 JS / CSS / HTML 是演示代码，不是实现来源**。不得把 `js/**` 的 `state`、`case` 分支、`setTimeout`、`localStorage`、内存数组翻译成 C#；每个原型 JS 文件头已标「原型模拟层 · 非规范」。
2. 动手前先扫一遍 `prototype-vs-src.md` 的 `MOCK-01…MOCK-12`；拿不准某段原型代码算不算模拟，按「有没有落到服务 / 用例 / 持久化」判断。
3. 原型里的 `toast(...)` 不代表需求闭环：**动作必须有真实副作用**（用例 → 服务 → 存储 / 状态），提示只是 `INotificationService` 的反馈（Toast 规格见 `global.md` §6）。
4. 原型没画 / 只弹提示 ≠ 不用实现。先看 `panels.md` 末尾「客户端已注册、原型无同名面板」与对应规范章节。
5. 规范与原型冲突：**以《UI 设计与交互规范》为准**，按规范改 `src/NetLens.UI`，并在提交说明里写明差异。
6. 可以直接复用的只有「表现层事实」：可见文案、按钮顺序与分组、表列名与顺序、面板名与分组、快捷键默认键位、色彩令牌值（经 `design/tokens/platform-tokens.json`）。
7. 改动原型里的 `data-act` / `data-field` / `PANEL_DEFS` / 对话框 / 页面后：重跑 `node tools/ui-spec.js`，并同步 `screens.md` / `global.md` 中受影响的小节；`node tools/ui-spec.js --check` 通过才算完成。
8. **面板承载面按 `panels.md` 与 §26.3.1 分流**：内容少的面板（只读表 / 少量开关）放右侧功能坞（`dock`）；内容多且复杂的（多页签、长文本 / 大段输出、列表 + 编辑 / 发送 / 测试复合、并排对照）以对话框窗口 / 工具窗承载（`dialog`），不要塞回右侧 Dock，也不要照抄原型的 `state.panelDialog` / `openPanel(id)`（`MOCK-12`）。
9. **面板内容按 §26.3.2 组织**：指标条（kpi）只放 2–4 个能从数据算出的数字，不要用装饰性文案凑数；双栏（左清单 / 右主体）只用于「多选一 → 看详情」的弹窗面板，移动端必须能叠成单列；字段校验在输入时给结果、失败不提交（`editpkt` 的 `edit-send` 只是原型示例，客户端以真实校验器为准）；列表为空或无匹配时必须给空状态（原因 + 主操作），不要留空白表格；面板底部可给 2–3 个「相关面板」入口（按当前通道可见性裁剪）；轻量面板可「放大」到对话框窗口查看（同一面板视图，不复制实现）。原型的 `REPLAY_SCHEMES` / `MOCK_RULES` / `EDIT_CFG` / `PANEL_RELATED` / `state.dpQuery` 只是演示数据或原型状态（`MOCK-01`），不要当领域模型。

## 7. 维护与校验

```bash
# 1) 从原型重新生成 manifest.json / panels.md / actions.md / fields.md
node tools/ui-spec.js

# 2) 校验：生成物一致 + 原型 banner + 描述层锚点 / 索引完整（可入 CI）
node tools/ui-spec.js --check

# 3) 文档表格 / 引用 / 版本地图门禁
node tools/doc-lint.js

# 4) 原型自身回归（在 docs/ui-prototype 下）
node tests/buttons.check.js     # data-act 全部有处理器 + 交互行为
node tests/channels.check.js    # 三通道隔离 / 工具 / 视图口径
node tests/toolbox.check.js     # 协议工具箱
node tests/wechat.check.js      # 微信与小程序工作台
node tests/contrast.check.js    # 令牌副本与对比度
node tests/seq.check.js         # TCP 序列表模拟 + 演示控制条（暂停 / 单步 / 倍速 / 重置）
node tests/surface.check.js     # 面板承载面分流（dock / dialog、弹窗互斥与逐层关闭、工具菜单徽标）
node tests/content.check.js     # 面板内容与易用性（指标卡 / 双栏 / 7 个双栏弹窗 / 清单过滤 / 空状态 / 相关面板 / 放大弹窗 / HTTP 校验）
```

改 `tools/ui-spec.js` 里的人工配置时注意：`SCREENS` / `DIALOGS` 的 `anchor` 必须与 `screens.md` / `global.md` 的 `<a id="…">` 一致；`ACTION_SECTIONS` 必须覆盖全部 `data-act` 前缀，漏了会在生成时报错；`PANEL_SRC` 改了要同步 `panels.md` 说明。
