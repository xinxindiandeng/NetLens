# ADR-0002 桌面端引入 TKCode.Arc 1.1.0 作为控件与主题来源

- 状态：已接受（2026-12-21）
- 决策范围：仅 `src/NetLens.UI`；不改变 Kernel/Services/Application 分层与契约，也不改变 ADR-0001 的 MVVM 实现方式。
- 关联：ADR-0001（Avalonia 12 + 手写 MVVM）、《UI 设计与交互规范-v3.8》§31（Arc 组件库接入规范）。

## 背景

ADR-0001 决策「不引入第三方 UI 控件库」，备选表里把 `TKCode.Arc` 标为「本机 NuGet 缓存无此包」。
UI 规范 §31 已把 Arc 定为桌面端的控件与主题来源，但目标版本 1.3.x 要求 Avalonia `[12.2.1, 13.0.0)`，而仓库锁定 Avalonia 12.1.6。
本轮要把 HTML 原型（`docs/ui-prototype/`）里的「实时抓包」和「协议工具箱」落成真实的 Avalonia 界面，
手写控件树在表格/输入/页签上重复样板太多，因此复核本机缓存后决定接入 Arc。

## 决策

1. **单包接入**：只加 `TKCode.Arc` **1.1.0**（本机 NuGet 缓存可用版本），不加 `Fonts`/`Blocks`/`AdvancedCharts` 等；等宽文本继续用系统 `Consolas`。
   1.1.0 依赖 Avalonia `[12.1.5, 13.0.0)`，与仓库的 12.1.6 兼容；**不升级 Avalonia**。
2. **集中版本管理**：`Directory.Packages.props` 增加 `TKCode.Arc` 的 `PackageVersion`，csproj 只写 `PackageReference`；
   与 §31.2「同版本锁定」一致，后续升级按 §31.6 的独立 PR 流程。
3. **初始化**：`Program.BuildAvaloniaApp()` 使用
   `UseArc(arc => arc.UseArcControls().WithTheme(theme => theme.Appearance(ArcAppearance.System)))`；
   `App.Initialize()` 仍保留 `FluentTheme`，让未替换的 Avalonia 原生控件（`TextBlock`、`DockPanel`、`ListBox` 等）有基础样式。
   运行冒烟未观察到双主题冲突（无双重边框/字体异常），因此不删除 Fluent；若后续出现冲突，删除 Fluent 并在本条补记。
4. **与 ADR-0001 的关系**：ADR-0001 第 3 条的「不引入 TKCode.Arc」与备选表中「本机缓存无此包」的结论由本 ADR **取代**；
   MVVM 手写（`ObservableObject`/`AsyncCommand`）、视图零业务逻辑、依赖方向等其余条款仍然有效。
5. **1.1.0 的真实能力边界**（用本机 DLL 反射核对，不采信在线文档 1.3.4）：可用 `Button`(Variant/IsLoading)、`Input`/`Textarea`
   (`Label`/`Placeholder`/`Description`)、`Combobox`(`TextSelector`)、`Tabs`/`TabItem`、`Table`+`DataTableColumn`
   (`Binding`/`ValueSelector`/`SelectionChanged`)、`Badge`、`EmptyState`、`SearchField`。
   1.1.0 **没有** `Card`/`Toast`；`SegmentedItem` 是 internal（无法在 C# 里构造），因此抓包模式选择改用 `Combobox` 绑定字符串。
   这些偏差只在 `NetLens.UI` 内部消化，不进 ViewModel。
6. **原型 → 落地映射**：`docs/ui-prototype/` 只作为交互原型。抓包页的「参数 → 开始/停止 → 实时包表 → 详情」与
   工具箱的「工具清单 → 输入 → 执行 → 输出」在 `CapturePage`/`ToolboxPage`/`LibraryPage` 中用 Arc 控件重建，
   逻辑全部落在 `CaptureViewModel`/`ToolboxViewModel`/`MainViewModel`，并由 `ShellViewModel` 组合成三页签。

## 备选方案

| 方案 | 未采用原因 |
|---|---|
| 继续手写 Avalonia 控件树（ADR-0001 原结论） | 表格/输入/页签样板重复度高，且与 UI 规范 §31 的方向相反 |
| 在线文档版本 1.3.x + Avalonia 12.2.x | 本机缓存无 1.3.x；升 Avalonia 会牵动全仓回归，本轮收益不足 |
| 引入 ComunityToolkit.Mvvm 一起替换 | 不在本任务范围；MVVM 手写层已稳定且有测试 |

## 后果（正面/负面）

- **正面**：输入/表格/页签/徽标直接复用 Arc，视图代码显著变短；主题与令牌来源与 UI 规范一致；只加一个包，回退只需删两行。
- **负面**：Arc 1.1.0 与规范文档的目标版本（1.3.x）有差距，`Card`/`Toast` 暂缺，页面卡片与轻提示改用 Avalonia 原生容器与状态栏文本；
  后续升级到 1.3.x 需要同时满足 Avalonia `≥12.2.1`。
- **未验证项**：本轮只做了启动冒烟（窗口存活、无 stderr、无未处理异常），交互级人工点验（切页签、真实抓包、逐工具点击）仍需在有 Npcap + 管理员权限的桌面会话中完成。

## 复审条件

- 升级 Avalonia 或 Arc（尤其跨越到 1.3.x）时；
- 需要 `Card`/`Toast`/`SegmentedControl` 等 1.1.0 缺失能力，且自绘成本高于升级成本时；
- Arc 出现阻塞性缺陷（渲染/输入/启动失败），需要整体回退到「Fluent + 手写控件」时（删除两个包引用与 `UseArc` 调用即可）。
