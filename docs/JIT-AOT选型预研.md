# JIT 与 NativeAOT 选型预研（NetLens）

> 对象：本仓库 NetLens 架构文档集（主文档《[架构设计-v2-内核模块服务应用UI.md](./架构设计-v2-内核模块服务应用UI.md)》v3.15；旧版《架构设计方案》已归档到 `docs/archive/`）
> 环境：Windows 10 x64，.NET SDK 10.0.404 / 11.0.101（探针目标 `net10.0`，win-x64），MSVC 链接器可用
> 方式：文献分析 + 本机最小探针实测（探针位于临时目录，不进入仓库）
> 修订：2026-12-19 文档梳理——对象改指拆分后的主文档，旧方案引用标注归档；结论与探针数据不变；2026-12-19 v3.15 版本对齐（无内容变更）

---

## 0. 结论（TL;DR）

**推荐"混合策略：JIT 为主运行时、NativeAOT 用于边缘可执行体"，而不是全 JIT 或全 AOT。**

| 可执行体 / 库 | 推荐形态 | 一句话理由 |
|---|---|---|
| `NetLens.Core` 及各引擎库 | 目标 `net10.0`，**按 AOT/裁剪友好规范编写**，两种宿主都能用 | 核心是纯计算/模型/接口，避免反射依赖成本可控 |
| `NetLens.App`（Avalonia 桌面端） | **CoreCLR JIT**（self-contained 单文件 + R2R，可选轻度裁剪） | 必须动态加载第三方插件（ALC）、Roslyn/Python 脚本、表达式编译，JIT 是唯一无妥协方案 |
| `NetLens.Cli` | **双发布**：AOT 版（抓包/搜索/发送/过滤/导出）+ JIT 版（脚本、插件、AI 扩展命令） | CLI 启动快、体积小，但复杂扩展能力需要 JIT |
| `tools/netlens-agent` | **NativeAOT** 单文件 | 部署到服务器/路由器/Termux，2~10MB 级体积、毫秒级启动，功能面固定无需插件 |
| `NetLens.Mcp` | 首期 **JIT**；后续可改为自实现 JSON-RPC + AOT | 依赖 MCP SDK 与工具注册反射，先保守 |
| `NetLens.WebConsole` | 跟随宿主（桌面进程内 JIT 托管即可） | 不是独立发布物 |
| `NetLens.Mobile.Android` | **.NET for Android（Mono，Release AOT + 解释器回退）**，Avalonia/.NET 原生 UI | 官方 NativeAOT 不支持 Android 目标；动态插件/脚本在移动端禁用 |
| `NetLens.Mobile.iOS` | **.NET for iOS（Mono 全 AOT，平台强制）**；VPN 扩展 Swift | iOS 禁止 JIT 与动态加载，按 AOT 约束设计 |

**实测要点（.NET 10 win-x64 NativeAOT）**：
- `AssemblyLoadContext.LoadFromAssemblyPath`、`Assembly.LoadFrom`、`Reflection.Emit.DynamicMethod` 直接抛 `PlatformNotSupportedException` —— **插件热加载与动态 IL 生成在 AOT 下不可行**；
- 默认 `JsonSerializer` 反射序列化直接抛 `InvalidOperationException` —— **必须用 `JsonSerializerContext` 源生成**；
- `Expression.Compile()` 在 .NET 10 AOT 下**可以运行**（走解释执行路径，非原生代码生成）—— 过滤器 DSL 可在 AOT 下工作，但性能与优化策略需独立设计后端；
- 探针程序体积：AOT 2.84 MB vs JIT 自包含单文件（压缩）37.6 MB；启动：AOT 平均 9.4 ms vs JIT 单文件平均 43.2 ms。

---

## 1. 概念澄清：不是"JIT vs AOT"二元选择

### 1.1 .NET 的发布形态

| 形态 | 运行时 | 代码生成 | 典型体积（Avalonia 级应用） | 启动 | 动态加载/动态代码 | 说明 |
|---|---|---|---|---|---|---|
| Framework-dependent JIT | 需装 .NET 运行时 | 启动/分层 JIT（含动态 PGO） | 几 MB | 取决于运行时版本 | 支持 | 开发最快，依赖用户环境 |
| Self-contained JIT | 自带 CoreCLR | JIT/R2R | 80~150 MB（单文件+压缩可降） | 数百 ms~2s | 支持 | 桌面端默认推荐 |
| Self-contained JIT + ReadyToRun（R2R） | 自带 CoreCLR | 关键路径预编译为原生码，其余仍 JIT | 略增 | 明显改善 | **仍然支持** | **保留全部动态能力，同时接近 AOT 启动速度** 的折中 |
| NativeAOT | 无运行时 JIT（AOT 运行时） | 全部编译期静态原生码 | CLI 2~15 MB；Avalonia 30~60 MB（估） | 极快（十毫秒~百毫秒级） | **不支持** 运行时加载托管程序集/Reflection.Emit | trimming 强制开启，反射需依赖静态分析保留 |
| .NET for Android（Mono） | 内嵌 Mono | Debug 解释/JIT；Release 混合 AOT + 解释器回退 | — | — | 部分支持（有解释器/动态加载） | 与 CoreCLR NativeAOT 是两条技术路线 |
| .NET for iOS（Mono） | 内嵌 Mono | **全 AOT（平台禁止 JIT）** | — | — | 动态加载受限 / 脚本只能用纯解释器 | 由 iOS 系统限制决定 |
| Blazor WASM | — | 解释或 AOT | 不适用于本项目（非桌面） | — | — | 不选 |

> 关键点：**JIT 不等于发布时必须依赖用户装运行时**（可 self-contained）；**AOT 不等于"禁用反射"**（而是要求静态可分析，需要源生成 / `DynamicallyAccessedMembers` 标注 / 保留清单）。

### 1.2 对移动端的修正

旧版《架构设计方案》（已归档）「26.5」「28.2」曾写"Android NativeAOT 内嵌 `libnetlens_core.so`"，预研后修正为：
- 截至 .NET 10/11，官方 NativeAOT 支持目标是 Windows/Linux/macOS 的 x64/arm64（及部分 linux-bionic 实验），**Android/iOS 官方不提供 NativeAOT**；
- **Android 使用 .NET for Android 运行时（Mono，Release 启用 AOT + 解释器回退）**，托管核心与 UI 同进程运行即可，不需要编成 `.so`；社区 NativeAOT-Android 分支仅可作技术预研，不进入主路线；
- iOS 因系统禁止 JIT，.NET for iOS 默认走 Mono 全 AOT，动态加载/脚本能力受限，与 NativeAOT 限制形态类似（但两者是不同运行时）。

---

## 2. 本机探针实测（.NET 10，win-x64）

### 2.1 探针内容

一个最小控制台程序，依次执行 6 项对本项目关键的能力，然后分别用 `dotnet`（JIT）和 `dotnet publish -p:PublishAot=true`（NativeAOT）对比。另构建一个独立类库 `PluginLib.dll` 测试运行时加载。

### 2.2 能力对比结果

| 能力 | JIT（CoreCLR） | NativeAOT |
|---|---|---|
| `RuntimeFeature.IsDynamicCodeSupported` | `true` | `false` |
| `Expression.Lambda(...).Compile()` | ✅ 返回 42 | ✅ 返回 42（解释执行路径；无原生代码生成） |
| `Expression.Compile(preferInterpretation: true)` | ✅ | ✅ |
| `JsonSerializer.Serialize(匿名对象)`（反射模式） | ✅ `{"A":1,"B":"x"}` | ❌ `InvalidOperationException: Reflection-based serialization has been disabled for this application...` |
| `AssemblyLoadContext.LoadFromAssemblyPath(plugin.dll)` 并反射调用方法 | ✅ 成功调用 `PluginLib.Plugin.Hello` | ❌ `PlatformNotSupportedException` |
| `Assembly.LoadFrom(plugin.dll)` | ✅ | ❌ `PlatformNotSupportedException` |
| `new DynamicMethod(...).CreateDelegate()`（Reflection.Emit） | ✅ 返回 3 | ❌ `PlatformNotSupportedException: Dynamic code generation is not supported on this platform` |
| `Activator.CreateInstance(Type.GetType("System.Text.StringBuilder"))` | ✅ | ✅ |

结论：**实测直接验证了 AOT 下动态插件、动态 IL 生成、未标注的反射 JSON 全部不可用**；表达式编译在 .NET 10 上可用但不能依赖其 JIT 级性能。

### 2.3 体积与启动耗时（Hello World 探针）

| 指标 | NativeAOT | JIT 自包含单文件（压缩） |
|---|---|---|
| 可执行文件体积 | **2.84 MB**（另生成 12.97 MB pdb，可剥离/不随发布） | **37.6 MB** |
| 冷启动耗时（预热后 10 次平均） | **9.4 ms**（8.4~12.9） | **43.2 ms**（42.5~44.1） |
| 启动耗时比值 | 1x | ≈ 4.6x |

> 说明：这是 Hello World 量级，真实 Avalonia 桌面应用差距不会这么夸张：预计 JIT 自包含启动 0.5~2s（加 R2R 后可降到 ~0.3~1s），NativeAOT 可能 0.2~0.5s（取决于 Avalonia/XAML/字体/Skia 初始化）。CLI/Agent 这类小进程的收益最确定。
> （探针未采集到可靠峰值内存数据，且 Hello World 内存无参考意义；经验上 NativeAOT 常驻内存显著低于 CoreCLR，但抓包软件内存大头在缓冲池与包存储，需另做压测。）

### 2.4 构建侧观察

- AOT 发布必须生成原生代码并链接（Windows 需 MSVC 链接器），耗时明显长于普通发布；
- **AOT 不能像自包含 JIT 那样"一条命令跨 RID 发布"**：Windows/Linux/macOS 各目标一般要在对应 OS 的构建机（或交叉工具链/容器）上分别构建，CI 矩阵成本更高；
- AOT 发布时分析器立刻报告了 `IL2026`（trim 反射）、`IL3050`（AOT 动态代码）警告——这正是我们可以利用的"AOT 规范守门员"。

---

## 3. 结合本项目的优缺点分析

### 3.1 维度对照

| 维度 | JIT（CoreCLR，可配 R2R/单文件） | NativeAOT | 对本项目权重 |
|---|---|---|---|
| 启动速度 | 一般（R2R 改善） | 优秀（数倍~数十倍） | 中：桌面可接受 1s 内；Agent/CLI 敏感 |
| 稳态性能 | 优秀：分层编译 + 动态 PGO + OSR，长跑越热越快；`Expression.Compile` 生成优化 IL | 良好：无分层/动态 PGO；启动即峰值；小函数内联激进 | 高：抓包管线是长期热路径，JIT 稳态不弱于 AOT，部分场景更优 |
| 内存占用 | 较高（运行时元数据/代码缓存/JIT 内存），抓包缓冲池另计 | 较低（无 JIT/元数据），适合小内存设备/边缘节点 | 中：桌面无压力；Agent/路由器敏感 |
| 分发体积 | 大（自包含 80MB+；裁剪有风险） | 小（CLI 数 MB~十几 MB） | 中：Agent 单文件分发体验关键 |
| **动态加载插件** | ✅ `AssemblyLoadContext` 完整支持，可卸载、隔离、版本共存 | ❌ `PlatformNotSupportedException`（已实测）；只能用"编译期包含"或**进程外插件宿主** | **极高**：架构核心卖点是"方便拓展"，第三方插件生态离不开 |
| **运行时脚本** | ✅ Roslyn C# Scripting、Python.NET 原生可用 | ❌ Roslyn/Python 不可用；只能用纯解释器（Jint）或外部进程 | **极高**：架构文档 §10.5 明确 C#/Python/JS 三脚本宿主 |
| 动态代码/表达式 | ✅ `Expression.Compile`、Reflection.Emit 全支持 | 仅解释执行（.NET 10 实测可跑但无动态代码） | 中：过滤器编译可设计后端抽象，影响可控 |
| 反射与序列化生态 | ✅ 全兼容（System.Text.Json 反射、YamlDotNet、Serilog、EF Core 等） | ⚠️ 需源生成/标注/AOT 兼容库；任何新依赖都要验证 | 高：会用大量三方库（SharpPcap、Avalonia、AI SDK…） |
| 库兼容风险 | 低 | 中~高（反射型库、Avalonia 控件、测试框架、第三方 SDK） | 高：未来接新协议/AI 供应商库时约束明显 |
| 构建/CI 成本 | 低：任意 OS 交叉发布，秒级~分钟级 | 高：每 OS/arch 专门构建、原生链接器、耗时更长 | 中 |
| 调试与迭代 | 热重载、Edit&Continue、快速构建、堆栈友好 | 无热重载；符号/堆栈较弱；发布慢（分钟级） | 高：开发期体验直接影响迭代速度 |
| 安全/攻击面 | 含 JIT/动态加载，攻击面较大 | 攻击面更小、更难内存注入改写 | 低~中：抓包工具本身处理不可信输入，AOT 有加分但非决策项 |
| 跨平台一致性 | 各平台行为一致（Runtime Pack） | 各 RID 单独构建，有原生依赖/平台差异 | 中 |
| 移动端 | .NET for Android 可用；iOS 强制 AOT | 官方不支持 Android/iOS | 架构另有移动端约束（见 §5.11） |

### 3.2 为什么不能"全 AOT"

1. **插件体系直接不可行**（实测 `AssemblyLoadContext.LoadFromAssemblyPath` 抛异常）：架构里 Dissector/动作/渲染器/AI 工具/导出器/抓包源都是插件扩展点；
2. **脚本引擎不可行**：Roslyn 脚本本质是"运行时编译 + 加载程序集"，NativeAOT 不支持；Python.NET 也需要运行时动态加载；
3. **第三方库生态约束会持续拖慢开发**：每引入一个库（MCP SDK、AI SDK、Avalonia 控件、YamlDotNet 等）都要过 AOT/裁剪兼容审查；
4. **开发迭代变慢**：无热重载、发布耗时、调试信息弱，对一个功能面极广的抓包工具是长期负担；
5. **收益有限**：桌面端抓包工具最敏感的是**稳态吞吐与内存可控**，不是 200ms 启动；这些靠 JIT 分层编译 + 缓冲池 + 批量 UI 刷新解决，AOT 并不能带来量级提升。

### 3.3 为什么不能"全 JIT"

1. **`netlens-agent` / CLI 需要单文件、小体积、低内存、毫秒级启动**，部署到 Linux 服务器、OpenWrt 路由器、Termux 等资源受限环境，JIT 自包含体积与启动不划算；
2. AOT 的"无动态代码"约束换来更小的攻击面和更少内存开销，对无人值守的 Agent 进程是纯收益；
3. 架构上**核心引擎本来就是反射轻量的**（Span/二进制解析/管道/模型），让 Core 库保持 AOT-clean 的成本很低，可同时服务两种宿主——这是混合策略成立的前提。

---

## 4. 架构各组件的选型建议

| 组件 | 推荐 | 技术难度 | 关键原因与做法 |
|---|---|---|---|
| `NetLens.Core` / `Dissection` / `Capture` / `Flows` / `Filtering` / `Classification` / `Storage` 等引擎库 | **AOT-clean 的普通库**（`IsAotCompatible=true`） | 中 | 避免反射扫描/EF Core/Newtonsoft；JSON 用源生成；显式注册表；用分析器当 CI 门禁 |
| `NetLens.Proxy` / `NetLens.Rules` | 库层 AOT-clean，但"脚本宿主"作为独立可选子模块（仅 JIT） | 中 | `IScriptHost` 运行时能力探测：JIT 环境启用 Roslyn/Python，AOT 环境启用 Jint 或禁用；规则引擎核心不含反射 |
| `NetLens.Plugins` | **仅 JIT 宿主启用**；AOT 宿主下自动禁用并在 UI 标注 | 低（JIT 内） | 通过 `RuntimeCapabilities.DynamicAssemblyLoading` 控制；若未来需要 AOT 宿主插件，改**进程外插件宿主**（§5.1） |
| `NetLens.AI` | Provider 用 `Microsoft.Extensions.AI`/HTTP + 源生成模型；工具注册显式化 | 中 | MCP SDK / 部分 SDK 可能反射重，Agent 端 AOT 不包含 AI；桌面 JIT 直接可用 |
| `NetLens.App`（Avalonia） | **JIT 自包含 + R2R**（默认）；NativeAOT 仅作为后续实验项 | JIT：低；AOT：高 | 需要编译绑定/避免反射 DataTemplate 才能 AOT；插件/脚本能力依赖 JIT |
| `NetLens.Cli` | AOT 主发布 + JIT 全功能发布 | 低~中 | 子命令按能力分层：AOT 版覆盖 capture/search/filter/send/export/ai-http；脚本/插件子命令走 JIT 版或提示不可用 |
| `tools/netlens-agent` | **NativeAOT**（各 RID 单文件） | 中 | 只引用 AOT-clean 子集：Capture+Dissection+Flows+编码；不引用 Roslyn/Plugins/Avalonia/SQLite-EF |
| `NetLens.Mcp` | 首期 JIT；二期评估手写 stdio JSON-RPC + 源生成 → AOT | 中 | MCP SDK AOT 兼容性需 spike；工具集本身复用 `AiToolRegistry` |
| `NetLens.WebConsole` | 随桌面进程（JIT）内嵌；若独立部署用 ASP.NET Core Minimal API + 源生成 | 低 | Minimal API 支持 AOT；或直接挂 Kestrel 静态文件+JSON-RPC |
| `NetLens.Mobile.Android` | .NET for Android（Mono，AOT+解释器回退） | 中 | 禁用第三方插件；脚本使用 Jint 解释器或关闭；绑定 `VpnService` |
| `NetLens.Mobile.iOS` | .NET for iOS（Mono 全 AOT） | 中~高 | 平台强制；不做动态加载；VPN 扩展用 Swift 薄透传 |
| `ios/NetLensTunnelExtension` | Swift 原生 | 中 | 与 .NET 无关，避免运行时内存限制 |

---

## 5. 具体技术难点清单与对策

### 5.1 动态插件加载（难度：对 AOT 不可行 / 对 JIT 低）

- **实测**：NativeAOT 下 `AssemblyLoadContext.LoadFromAssemblyPath`、`Assembly.LoadFrom` 均 `PlatformNotSupportedException`；
- **对策（JIT 宿主）**：按架构文档 §15 用可卸载 `AssemblyLoadContext` + 清单 + 权限，完全可行；
- **对策（若未来必须 AOT 宿主）**：`NetLens.PluginHost` 独立 JIT 进程 + 命名管道/stdio JSON-RPC 或共享内存；插件调用变成跨进程消息（dissector 每包 RPC 不现实，仅适合低频扩展点如 AI Tool、Exporter、Classifier；高频 Dissector 插件仍需 JIT 宿主）；
- **架构动作**：`RuntimeCapabilities.DynamicAssemblyLoading` 门控，UI 在 AOT 模式隐藏"插件市场/加载本地插件"。

### 5.2 运行时脚本（难度：AOT 高/不可行，JIT 低）

- Roslyn C# 脚本、Python.NET 都依赖动态加载/编译 → AOT 不可用；
- **对策**：
  - 桌面 JIT：完整 C#/Python/JS 宿主（架构原设计）；
  - AOT（CLI/Agent）：只保留 **Jint（纯解释执行，无动态加载）** 作为脚本后端，且默认禁用；或通过 `--script-host` 调用外部 JIT 进程；
  - 移动端：仅 Jint 或禁用脚本；规则配置（YAML/JSON 声明式）保持可用；
- **架构动作**：`IScriptHost` 增加 `ScriptHostCapabilities(bool RequiresDynamicCode, bool RequiresDynamicLoading)`；`ScriptEngine` 启动时按能力注册可用宿主。

### 5.3 过滤器 DSL 的表达式编译（难度：中，可控）

- 实测 .NET 10 NativeAOT 下 `Expression.Compile()` 可运行（解释路径）：说明 AOT 下**功能可保留**；
- **风险**：解释执行比编译委托慢；AOT 下没有 Reflection.Emit 优化空间；
- **对策**：定义 `IFilterExecutionBackend`：
  - `DelegateFilterBackend`（JIT）：`Expression.Compile()` 生成委托（架构原设计）；
  - `InterpretedFilterBackend`（AOT 或表达式过大时）：自研 AST 求值器（可专门优化热点字段访问器）；
  - 选择依据：`RuntimeFeature.IsDynamicCodeSupported` + 表达式复杂度阈值；用基准测试（golden pcap 回放）对比两者吞吐，若解释器在 AOT 下不达标，Agent 端可只支持简化过滤或预编译常用规则。

### 5.4 JSON / 序列化（难度：低~中，规范问题）

- 实测 AOT 下反射序列化默认抛异常；
- **对策**：所有跨进程协议（Tunnel 帧、WebConsole API、MCP、AI 工具参数、项目归档元数据）使用 `System.Text.Json` 源生成 `JsonSerializerContext`；工程设置 `JsonSerializerIsReflectionEnabledByDefault=false` 让问题在运行时前暴露；
- 避免在 Core 中使用 Newtonsoft.Json、YamlDotNet 反射模式（自定义定义文件用简单 YAML→源生成/手写解析，或把 YAML 解析限制在 JIT 宿主侧）；
- MessagePack-CSharp 需 v3 SourceGenerator 或换手动 `MessagePackWriter`；Protobuf 用 Google.Protobuf（AOT 友好）。

### 5.5 DI / 配置 / 模块注册（难度：低~中）

- 避免 `Assembly.GetTypes()` 扫描、`ActivatorUtilities` 反射构造、`services.AddXXX` 基于反射的程序集扫描；
- **对策**：显式注册（`AddCaptureModule(services)` 手写工厂 lambda）；配置用 `ConfigurationBinder` 源生成或手写绑定；日志用 `[LoggerMessage]` 源生成；插件/模块发现仅在 JIT 宿主做扫描，AOT 宿主用静态 `ModuleCatalog`（可由源生成器产出）。

### 5.6 三方库 AOT 兼容性清单（需逐个 spike 验证）

| 库 | 预估兼容性 | 备注 |
|---|---|---|
| SharpPcap / Npcap / WinDivert / libpcap P/Invoke | 基本可用 | 纯 P/Invoke；注意单文件下本地 DLL 提取与 `NativeLibrary` 解析、RID 资产 |
| System.Net.Quic（MsQuic） | 可用 | 原生库随运行时；RID 资产包含 |
| `Microsoft.Data.Sqlite` + `SQLitePCLRaw` + FTS5 | 可用 | 原生 sqlite 库；不要用 EF Core（EF Core 不 NativeAOT） |
| `System.Text.Json` 源生成 | 可用 | 必须源生成 |
| Avalonia + MVVM Toolkit | 部分（需编译绑定与实测） | `ObservableProperty` 源生成没问题；XAML/DataTemplate 反射绑定、三方控件需逐一验证；首期不做 AOT 桌面 |
| SkiaSharp / 字体 / 图片解码 | 需验证 | 原生库 + 字体资源打包 |
| JiebaNet.Segmenter | 需验证 | 词典文件按内容文件随发布复制（既往经验：词典缺失会 FileNotFound）；AOT 下注意资源打包路径 |
| Roslyn / Python.NET | ❌ 不可用（AOT） | 仅 JIT 宿主 |
| Jint | 可用（纯解释器） | AOT 下的脚本替身 |
| Serilog（部分 sink/反射解构） | 需保守配置 | AOT 宿主可换 `Microsoft.Extensions.Logging` 控制台/JSON 或手写 sink |
| MCP SDK / Microsoft.Extensions.AI 各家 SDK | 需 spike | 可能用到反射/动态序列化；AOT 宿主暂不包含 AI |
| Avalonia.Controls.DataGrid / 图表等三方控件 | 需 spike | 不进入 Agent/CLI，只影响桌面 AOT 实验 |

### 5.7 Avalonia 桌面 NativeAOT（难度：高；首期不做）

- 需要：全部使用 `x:DataType` 编译绑定、避免 `Activator.CreateInstance`/反射 DataTemplate、检查主题/样式/字体/诊断插件、逐控件验证（DataGrid、图表、弹窗服务）；
- 收益：启动从 ~1s 降到几百 ms、安装包略小；
- 成本：与插件/脚本/表达式/三方库生态冲突，迭代变慢；
- **建议**：先用 `PublishReadyToRun=true` + 单文件把启动压到可接受；将 NativeAOT 桌面列为"可选实验"，只有在启动/体积成为主要投诉且插件需求可剥离时才推进。

### 5.8 P/Invoke 原生库与单文件（难度：低~中）

- SharpPcap（Npcap/libpcap）、WinDivert、libnetfilter_queue、Tun2Socks 本地库、MsQuic、SQLite 等原生依赖：
  - 按 RID 打包（`runtimes/win-x64/native/...` 等）；
  - 单文件发布配置 `IncludeNativeLibrariesForSelfExtract` 或 `NativeLibrary.SetDllImportResolver` 从指定目录/资源加载；
  - 本机未安装 Npcap 时 `CaptureSourceResolver` 已设计能力探测与回退，与 AOT 无关。

### 5.9 CI 与跨平台构建（难度：中）

- JIT 自包含：`dotnet publish -r <rid> --self-contained` 可在任意 OS 交叉发布；
- NativeAOT：`win-x64` 在 Windows runner、`linux-x64/arm64` 在 Linux runner（arm64 交叉需 clang/lld 与 sysroot）、`osx-arm64/x64` 在 macOS runner（Xcode）；CI 矩阵耗时显著增加；
- **对策**：AOT 仅用于 `cli` 与 `agent` 两个工程，发布矩阵可控（约 5~6 个 RID）；把 AOT 发布与 AOT 冒烟测试放到单独的 CI job（不阻塞日常 PR）；
- 冒烟测试：对 AOT 产物跑 golden pcap 解析/过滤/导出用例，防止"编译通过但行为漂移"（trim 掉反射路径）。

### 5.10 调试与迭代（难度：低但影响大）

- JIT：热重载（Avalonia 支持 XAML/代码热重载部分场景）、Edit&Continue、即时调试；
- AOT：无热重载，堆栈/符号弱，发布分钟级；
- **对策**：开发与调试一律使用 JIT 构建；仅发布流水线跑 AOT；AOT 专属问题（trim/AOT 警告）通过分析器 + 冒烟测试兜底。

### 5.11 移动端运行时（难度：中~高，平台决定）

- **Android**：.NET for Android（Mono）；Debug 下解释/JIT，Release 启用 AOT + 解释器回退；插件禁用；脚本仅 Jint 或禁用；`VpnService` 绑定、AOT 启动速度、包体积需实测（Avalonia Android 启动约 1~2s 级，视设备）；
- **iOS**：Mono 全 AOT，禁止 JIT；任何"运行时生成代码/加载程序集"能力不可用；脚本只能纯解释器（且扩展内不放）；VPN 扩展 Swift；
- **对策**：核心库的所有"动态能力"通过 `RuntimeCapabilities` 统一探测；移动端 UI 自动隐藏插件/脚本等入口；共享业务逻辑不依赖反射。

### 5.12 裁剪（Trimming）风险（难度：中）

- JIT 自包含若开启 `PublishTrimmed`，Avalonia/XAML/JSON/DI 反射路径易被剪掉导致运行时异常（`MissingMethodException` 等）；
- **对策**：桌面 JIT 首版**不裁剪**（或仅 `TrimMode=partial` 针对非 UI 库）；先用体积可接受换稳定；如必须裁剪，建立启动+核心路径自动化冒烟用例。

---

## 6. 后期修改与扩展的影响

| 变更场景 | 对 JIT 方案的影响 | 对 AOT 方案的影响 | 综合难度 | 建议 |
|---|---|---|---|---|
| 新增内建 Dissector | 写类 + 注册表注册（或反射扫描） | 需静态显式注册（或源生成），避免反射构造 | 低 | 注册表始终显式 + JIT 允许扫描兜底 |
| 新增规则动作/编解码器/AI 工具 | 实现接口 + 注册，或插件加载 | 必须显式注册；第三方不能动态加载 | 低（JIT）/中（AOT） | 统一显式注册 API |
| 新增 UI 页面/控件 | 任意 MVVM 写法 | 必须编译绑定、避免反射模板、需验证控件 | 低（JIT）/高（AOT） | 首期不用 AOT 桌面 |
| 第三方发布插件（Dissector/动作） | `AssemblyLoadContext` 直接加载，可卸载 | **不可行**，需进程外宿主（高频路径不适用） | 极低（JIT）/高（AOT） | 桌面必须保持 JIT |
| 新增脚本语言/脚本能力 | Roslyn/Python/JS 任选 | 只能用解释器或外部 JIT 进程 | 低（JIT）/高（AOT） | `IScriptHost` 能力门控 |
| 新增存储/导出格式 | 任选 JSON/CSV/HAR/自定义库 | 需 AOT 兼容库或手写读写 + 源生成 | 低~中 | 核心格式手写/源生成，保持双可用 |
| 新增抓包源（新驱动/新远程协议） | 添加 factory 实现 | P/Invoke 可用；需同步加入 AOT 工程编译范围 | 低~中 | 新源放 Core/引擎库，不依赖反射 |
| 新增平台目标（如 FreeBSD/loongarch/国产化） | 等 .NET 运行时支持即可交叉发布 | 需 NativeAOT 支持该 RID + 工具链 | 视平台 | Agent 可暂缓该平台 |
| 升级/新增三方依赖库 | 基本无约束 | 每个新库都要过 AOT/trim 审查，可能找不到替代 | 低（JIT）/高（AOT） | 依赖白名单 + AOT 兼容测试 job |
| 过滤器 DSL 新增函数/类型 | 编译委托自然支持 | 需同时实现解释后端的新操作 | 低（JIT）/中（AOT） | 测试用同一组用例覆盖两种后端 |
| 新增移动端功能 | 与桌面共享逻辑 | 平台本身 AOT/无动态加载，需能力门控 | 中 | 移动端不承诺插件/动态脚本 |
| 新增 AI 供应商接入 | SDK/HTTP 任选 | AOT 依赖 SDK 兼容性；建议走 HTTP + 源生成 | 低（JIT）/中（AOT） | Agent 端不含 AI，桌面 JIT 接入 |
| 调整序列化模型 | 改类即可 | 改类后源生成自动更新，但需注意多态/未知字段策略 | 低 | 统一 `JsonSerializerContext` |

**总体**：JIT 主方案下，后期"加东西"的边际成本最低；AOT 方案每一个扩展点都会引入"显式注册/兼容验证/可能不可行"的额外成本。混合策略把 AOT 限定在**功能面封闭、变更频率低、体积启动敏感**的 Agent/CLI 上，规避其扩展性短板。

---

## 7. 推荐的混合运行策略（落地规范）

### 7.1 工程配置基线

引擎类库（`Core/Capture/Dissection/Flows/Filtering/Classification/Storage/Codecs/Tunnel` 等）：
```xml
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework>
  <IsAotCompatible>true</IsAotCompatible>   <!-- 启用 AOT/Trim 分析器（IL2026/IL3050 等） -->
  <IsTrimmable>true</IsTrimmable>
  <EnableSingleFileAnalyzer>true</EnableSingleFileAnalyzer>
  <JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault>
</PropertyGroup>
```
- 引擎库出现 IL2026/IL3050 警告按错误治理（`TreatWarningsAsErrors` 或专用 AOT 构建 job 中升级为错误）；
- `NetLens.App` / `NetLens.Proxy`（含脚本宿主）/ `NetLens.Plugins` / `NetLens.AI` 不设 `IsAotCompatible`（JIT 专属层）；
- `tools/netlens-agent`、`NetLens.Cli` 引用引擎子集并设 `<PublishAot>true</PublishAot>`、`<InvariantGlobalization>true</InvariantGlobalization>`（按需）。

### 7.2 运行时能力探测（统一门控）

```csharp
public static class RuntimeCapabilities
{
    public static bool DynamicCodeSupported => RuntimeFeature.IsDynamicCodeSupported;   // JIT=true, NativeAOT/iOS AOT=false
    public static bool DynamicAssemblyLoading { get; } = ProbeAssemblyLoading();       // NativeAOT=false（实测抛 PlatformNotSupported）
    public static bool RuntimeScripting => DynamicCodeSupported;                       // Roslyn/Python 仅 JIT
    public static bool InterpreterScripting => true;                                   // Jint 可用
    public static bool DynamicPlugins => DynamicAssemblyLoading;
    public static bool CompiledFilters => DynamicCodeSupported;

    private static bool ProbeAssemblyLoading()
    {
        if (!DynamicCodeSupported) return false;
        try { return AppDomain.CurrentDomain.GetAssemblies().Length > 0; }
        catch { return false; }
    }
}
```
- UI/服务注册按能力裁剪入口：`RuntimeCapabilities.DynamicPlugins` 为 false 时隐藏"插件"菜单、脚本语言选择只显示 Jint/禁用；
- `FilterCompiler` 选择 `DelegateFilterBackend` 或 `InterpretedFilterBackend`：`RuntimeCapabilities.CompiledFilters` 决定默认值，两个后端共用同一套过滤器测试向量。

### 7.3 插件外置宿主（仅当未来需要 AOT 宿主时）

- `NetLens.PluginHost`（JIT 进程，stdio/命名管道 JSON-RPC + 源生成消息）；
- 适用扩展点：AI Tool、Exporter、Classifier（低频）；**不适合**高频 Dissector/捕获源（跨进程开销）；
- 插件市场打包时附带清单，注明 `host: jit`。

### 7.4 构建与发布流水线

| 产物 | 发布方式 | 目标 RID |
|---|---|---|
| `NetLens.App` 桌面 | JIT 自包含单文件 + `PublishReadyToRun=true`（不裁剪）；可选实验 AOT 分支 | win-x64 / linux-x64 / osx-arm64 / osx-x64 |
| `NetLens.Cli` | ① AOT（核心子命令） ② JIT 自包含（全功能） | 同上 + linux-arm64 |
| `netlens-agent` | **NativeAOT 单文件**（`StripSymbols=true`） | linux-x64 / linux-arm64 / win-x64 / osx-arm64 |
| `NetLens.Mcp` | JIT 自包含 | 桌面三平台 |
| Android / iOS | .NET for Android / iOS 发布流程 | — |

- CI：日常 PR 跑 JIT 构建 + 单测；`release` 分支额外跑 AOT 发布 + AOT 冒烟（golden pcap：解析字段快照、过滤器结果、导出 HAR 结构、Tunnel 帧往返编码）；
- AOT 体积/启动回归检查（超过阈值告警）。

---

## 8. 后续待验证 Spike 清单（建议按序）

| # | Spike | 目标与验收标准 | 预估工作量 |
|---|---|---|---|
| S1 | Avalonia 桌面 AOT 实验 | 最小 Avalonia 应用（列表 + 编译绑定 + 数据网格）`PublishAot` 成功、冷启动与 JIT+R2R 对比、列出不兼容控件 | 2~3 人日 |
| S2 | 抓包栈 AOT 验证 | SharpPcap 打开 pcap 文件 + 自研 Dissector 解析 `win-x64`/`linux-x64` AOT 通过，字段快照一致；确认 Npcap 运行时依赖（不要求 AOT 下装 Npcap 也能测文件） | 1~2 人日 |
| S3 | 过滤器后端基准 | 同一组 100 条过滤表达式与 100 万包回放，对比 `DelegateFilterBackend`（JIT）与 `InterpretedFilterBackend`（AOT/解释）吞吐；确认 AOT 解释后端是否满足 Agent 需求 | 2 人日 |
| S4 | SQLite + FTS5 AOT | `Microsoft.Data.Sqlite` + FTS5 写入/搜索在 NativeAOT 下运行；中文 trigram/子串用例通过；测体积增量 | 1 人日 |
| S5 | MCP SDK / AI SDK AOT 探测 | 确认 Microsoft.Extensions.AI / ModelContextProtocol 在 NativeAOT 下能否完成初始化与一次工具调用；若失败，记录替代方案（HTTP + 源生成 JSON-RPC） | 1 人日 |
| S6 | 插件宿主 RPC 原型 | JIT 桌面加载 ALC 插件（已可）+ 进程外 plugin host 做一次 AI Tool 调用 RPC 往返，测延迟（目标 < 10ms/次） | 1~2 人日 |
| S7 | Android VpnService 壳 | .NET for Android 绑定 VpnService，验证 TUN 读写、前台服务、Release AOT 启动耗时与包体积 | 3~5 人日 |
| S8 | Avalonia R2R 启动优化 | 桌面 JIT + R2R + 单文件冷启动测量（目标 ≤ 1s，理想 ≤ 600ms） | 1 人日 |

---

## 9. 风险与回退

| 风险 | 影响 | 触发信号 | 回退/缓解 |
|---|---|---|---|
| 引擎库中大量反射导致 AOT 不可用 | Agent/CLI AOT 失败 | AOT 发布 IL2026/IL3050 无法消除或行为异常 | 将 AOT 范围缩小到"抓包解析导出"最小子集；其余功能走 JIT CLI |
| Avalonia 或关键控件不支持 NativeAOT | 桌面 AOT 不可行 | Spike S1 失败 | 桌面坚持 JIT+R2R（本方案默认即如此，无影响） |
| MCP/AI SDK 不兼容 AOT | MCP 无法 AOT 发布 | S5 失败 | MCP 采用 JIT 发布或手写 JSON-RPC |
| AOT 解释过滤器性能不达标 | Agent 端复杂过滤变慢 | S3 基准不达标 | Agent 端仅支持基础字段子集/预编译表达式；复杂分析回传桌面 |
| Android 运行时启动慢/包体积大 | 移动独立模式体验差 | S7 指标不达标 | 移动端主推"代理/VPN 隧道 + 桌面分析"，独立模式作为增强 |
| 裁剪/单文件剪掉反射路径 | 运行时随机异常 | 冒烟测试失败 | 桌面不裁剪；保留完整诊断日志与符号 |
| 跨平台 AOT CI 维护成本 | 发布流程变慢 | 构建时长/稳定性 | AOT 仅覆盖 CLI/Agent 少量 RID，独立 job，不阻塞 PR |

**决策触发条件**（何时考虑推进桌面 NativeAOT 实验）：① 插件需求可被明确剥离为可选组件；② 启动/安装体积成为核心指标；③ S1 与三方控件兼容性实测通过；④ 有专人维护 AOT CI。四条同时满足再推进，否则保持 JIT + R2R。

---

## 10. 附：探针代码要点（供复现）

```csharp
Console.WriteLine($"AOT={!RuntimeFeature.IsDynamicCodeSupported}");
Try("Expression.Compile", () => { var p = Expression.Parameter(typeof(int), "x");
    var f = Expression.Lambda<Func<int,int>>(Expression.Add(p, Expression.Constant(1)), p).Compile(); });
Try("JsonSerializer reflection", () => JsonSerializer.Serialize(new { A = 1, B = "x" }));
Try("ALC.LoadFromAssemblyPath", () => new AssemblyLoadContext("plugin", true).LoadFromAssemblyPath(pluginPath));
Try("Reflection.Emit", () => { var dm = new DynamicMethod("add", typeof(int), new[]{typeof(int),typeof(int)}); /* ... */ });
```
发布命令：
```bash
dotnet publish -c Release -r win-x64 -p:PublishAot=true -p:StripSymbols=true -o out-aot
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o out-jit
```
