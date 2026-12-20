# ADR-0001 桌面前端采用 Avalonia 12 + 手写 MVVM

- 状态：已接受（2026-12-21，v3.22）
- 决策范围：新增桌面宿主 `src/NetLens.UI` 与视图模型层；不改变 Kernel/Services/Application 既有分层与契约。
- 关联规范：《编程与架构规范》§24（ADR）、《UI 设计与交互规范-v3.8》§30/§31（MVVM、界面服务、原型边界）。

## 背景

NetLens 目前只有命令行宿主 `NetLens.Cli`，会话列表、导入、包列表、协议树详情、搜索和导出只能通过终端命令完成。
主文档 §1.5 与 UI 规范将 Windows 桌面端定位为 M2 起的可用闭环入口，第 2 章已规划 `src/NetLens.UI`，
但桌面技术栈、MVVM 实现方式与依赖边界尚未形成书面决策。团队要求：不引入重型第三方框架、
不把业务逻辑写入视图、保持「UI → Application → Services → Modules → Kernel」依赖方向，并能在离线环境构建与自动化验证。

## 决策

1. **技术栈**：`NetLens.UI` 使用 Avalonia 12.1.6（`Avalonia`、`Avalonia.Desktop`、`Avalonia.Themes.Fluent`，统一经 `Directory.Packages.props` 中央管理），
   桌面宿主形态声明为 `HostProfile.Desktop`。本机 NuGet 缓存可用的稳定版本为 12.1.6，暂不引入 Skia 之外的原生依赖与 UI 控件库。
2. **分层与组合根**：`NetLens.UI` 只引用 `NetLens.Application`、`NetLens.Services`、`NetLens.Modules.*` 与 `NetLens.Kernel`，**不引用 `NetLens.Cli`**；
   自带显式无反射组合根 `AppComposition`（与 CLI 同样用 `ComponentRegistry` 装配 SQLite 存储、解析管线、服务与用例，可选检测本机 tshark 兜底），
   视图模型只依赖用例（`ListSessionsUseCase`、`ImportCaptureFileUseCase`、`QueryPacketsUseCase`、`GetPacketDetailUseCase`、`SearchTrafficUseCase`、`ExportSessionUseCase`），不直接调用服务或模块。
3. **MVVM 实现**：手写 `ObservableObject`（`INotifyPropertyChanged` + `SetProperty`）与 `ObservableCollection` 承载状态，手写 `AsyncCommand` 承接按钮动作；
   **不引入** `CommunityToolkit.Mvvm` 源生成器，也**不引入**未在本机包缓存中的 `TKCode.Arc`。视图只做控件布局、事件转发与错误提示展示；
   标题/状态/协议树文本等展示值由 ViewModel 派生，避免「双真相」。
4. **首版视图**：`App`/`MainWindow` 用 C# 构建控件树（`FluentTheme`），不启用 XAML 编译期绑定与源生成；
   界面提供会话列表、导入路径、包列表、协议树详情、搜索与导出（pcapng/har/json/csv）六个闭环动作。
   该选择只是首版最小骨架手段，后续若迁移到 XAML 视图不改变第 2、3 条的分层与状态归属。
5. **入口与数据**：数据库路径沿用 `--db <path>` / 环境变量 `NETLENS_DB` / `%LOCALAPPDATA%/NetLens/netlens.db` 的解析顺序；
   视图模型可在无窗口状态下直接实例化，测试使用临时 SQLite 数据库与内存构造的 pcap 夹具，不依赖桌面会话。
6. **验证**：新增 `tests/NetLens.UI.Tests` 覆盖 ViewModel 端到端闭环（导入 → 列出会话 → 查询包 → 查看协议树 → 搜索 → 导出 → 错误路径），
   并在 `NetLens.Architecture.Tests` 固化「UI 引用 Application/Services、不被 Services/Application/Cli 反向引用」的依赖方向。

## 备选方案

| 方案 | 优点 | 未采用原因 |
|---|---|---|
| WPF（.NET 10） | Windows 原生、资料多 | 仅 Windows；与跨平台路线及既有 Linux/macOS 预留不一致 |
| WinUI 3 | Windows 11 视觉现代 | 打包/运行时部署复杂，非 Windows 构建与测试困难 |
| Avalonia + CommunityToolkit.Mvvm | 源生成属性/命令样板少 | 本机包缓存无该包，且新增源生成依赖与「核心依赖最小化」约束冲突；手写 INPC 代码量可控 |
| Avalonia + TKCode.Arc | 可能复用 UI 规范中的控件封装 | 本机 NuGet 缓存无此包，来源与维护性不明，先手写最小控件组合 |
| Electron / Tauri Web 前端 | 前端生态丰富 | 引入第二运行时与进程间 IPC，违背「核心零三方依赖、热路径避免跨进程」方向 |
| 全部写入 `NetLens.Cli` 复用 | 改动文件少 | 违反单一宿主职责；CLI 为控制台交互，桌面能力/生命周期与 CLI 不同 |

## 后果（正面/负面）

- **正面**：桌面端拥有独立宿主与清晰用例边界，可复用全部既有查询/导入/导出/搜索用例；依赖方向继续由架构测试守护；
  纯 ViewModel 测试可在 CI 无图形环境运行；Avalonia 版本与依赖范围集中可控。
- **负面**：新增 Avalonia 包与桌面构建产物，增大构建时间与安装体积；首版纯 C# 控件树不享受 XAML 设计器与编译期绑定检查；
  暂未接入实时抓包交互、文件选择对话框与可视化时间线（留待后续迭代），需要团队持续遵守「视图零业务逻辑」约定。
- **未验证项**：当前构建/测试环境未进行桌面窗口人工点验（无交互桌面会话）；逻辑闭环由无窗口 ViewModel 测试覆盖。

## 复审条件

- Avalonia 升级跨越主版本（如 13.x），或现有版本出现无法通过升级修复的渲染/输入缺陷；
- 视图规模增长到单文件控件树难以维护，需要引入 XAML/源生成 MVVM（届时以新 ADR 取代或补充本记录）；
- `NetLens.UI` 需要引用 `NetLens.Cli`、或业务逻辑开始进入 View 层，需先修订分层规范与架构测试；
- 新增桌面平台目标（如 macOS 签名分发）或引入新的第三方 UI 控件库。
