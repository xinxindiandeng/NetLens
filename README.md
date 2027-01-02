# NetLens

[![CI](https://github.com/xinxindiandeng/NetLens/actions/workflows/ci.yml/badge.svg)](https://github.com/xinxindiandeng/NetLens/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

NetLens 是一个面向 Windows 的抓包与流量分析工具，提供**命令行**与**桌面（Avalonia + TKCode.Arc）**两个宿主。
核心按「内核 → 模块 → 服务 → 应用层 → UI」五层拆分，业务规则全部落在用例层，视图层零业务逻辑。

## 已实现能力

| 领域 | 能力 |
|---|---|
| 实时抓包 | 网卡列表与选择、BPF 过滤、包数上限/时长上限、实时包表与增量刷新、按应用（PID/进程名/路径）定向抓包、应用聚合并选（`apps --by-app` / `--search` / `--include-system`）、应用候选字段（发布者 / 管理员提升 / 是否有可见顶层窗口，选择器「仅前台窗口」真实过滤与条目展示）、排除应用（`capture --exclude-app`）、启动前多选（应用选择器多目标 / 排除项 / 含子进程 → `StartCaptureRequestDto.AppIds` / `ExcludeAppIds`）、抓包中热更新目标（桌面目标条 chips 移除/追加/含子进程开关、`选择应用…` 应用选择器整体替换与 `UpdateTargetsAsync`，不中断抓包、不改已有包序号）与会话应用归属汇总（每应用包/字节/流/置信度与未归属率） |
| 归属判定 | 用户态连接表 + 进程快照归属，连接表缺失时用 ETW（NT Kernel Logger TcpIp）兜底，短连接尾部包走归属历史缓存；桌面归属诊断页（`AttributionDiagnosticsViewModel` + `DiagPage`：四组件探测 / Flow 过滤模式 / 实时计数 / 流归属表 TopFlows / 未归属率 / 建议 / 导出诊断包 / 组件指南，WinDivert 未接入如实提示） |
| 代理与 HTTPS 解密 | 本地 HTTP/SOCKS5 代理（同端口按首字节分流、SOCKS5 用户名密码认证与 UDP ASSOCIATE、上游代理链、手机配对页 `netlens.lan`）、CONNECT 命中主机的 HTTPS 解密（MITM：动态签发主机证书、客户端/上游 TLS、ALPN 协商 h2/http1.1）、代理明文落库（合成 TCP 帧落入代理会话，摘要含连接/解密/HTTP/2 连接/包/字节/HTTP 事务/HTTP/2 事务）、MITM 内 HTTP/2 帧解析（`Http2ClientCodec`：前言/帧头/SETTINGS/HEADERS+CONTINUATION/DATA/RST_STREAM、HPACK 解码、按流聚合 `Exchange`）与写侧重分帧（`HpackEncoder` + `WriteResponseAsync`/`WriteRstStreamAsync` 按对端帧上限重分帧写出响应/重置流）、Exchange 批提交（`IExchangeSink` 契约 + `ExchangeBatchPump` 64 条/200 ms 攒批 + WS 消息批计数）、根 CA 生成/安装/导出（Windows 用户/本机信任库）与系统代理快照恢复 |
| 改包与协议修复 | 改包引擎（原始帧字节算子 Insert/Delete/Replace/Patch/Fill/Expression、语义字段定位、校验/干跑预览/执行）；协议修复器链按 Order 链式运行：TLS 记录（原始平面变长拒绝 / 应用平面重分片）、HTTP/1.x（`Content-Length` 重写、`chunked` 重分块、冲突 TE 清理）、HTTP/2（原始平面变长 `MOD.H2_RAW_UNSUPPORTED`、定长放行）、TCP（校验和 + 序号补偿表 `SequenceAdjustmentTable` 登记与 ack 补偿）、UDP、IPv4/IPv6（长度/校验和，分片拒绝变长）；应用平面断点放行（`BreakpointEdit` 语义编辑、`BreakpointResume` 通道、失败原样放行回滚）；应用平面重写通道（`IRewriteEngine`/`RewriteEngine` 条件匹配与 `rewrite-request`/`rewrite-response` 动作、`ProxyRewrite` 一次性规则改写 Exchange）；重放重发通道（`IReplayEngine`/`ReplayService.ResendRequestAsync` 直连重放改后请求、`ReplayResend` 一次性语义编辑）；序号补偿器（`TcpSequenceCompensator` 补偿同连接后续包 TCP seq/ack 并重算校验和，`FlowTable` 淘汰钩子 `ResetFlow` 清双向登记，引擎 `CompensateSequence` 共用同一张表） |
| 微信与小程序 | 合规授权门控（未授权不读取、不渲染任何包数据）；CLI `wx`（`status/consent/list/import/unpack/delete/files/cat`，`--appid/--overwrite/--revoke/--file/--max`）与桌面工作台；`V1MMWX` 解密（显式 appid 或导入登记回退）、`wxapkg` 只读安全解包（入口路径校验防穿越、产物目录隔离、`manifest.json` 含每文件 SHA-256）；产物文件严格 UTF-8 文本预览/截断/二进制占位，仅允许读取清单登记路径；删除级联清理产物 |
| 解析 | 内置 18 个解析器：Ethernet / VLAN / Linux SLL / Null Loopback / IPv4 / IPv6 / TCP / UDP / ICMP / ARP / DNS / HTTP/1.1 / TLS（记录头、握手、SNI、ALPN，仅明文不解密） / HTTP/2（明文前言与无前言帧序列、帧头帧体、HPACK 静态表） / WebSocket（帧头、掩码还原、控制帧关闭码，握手标注） / STUN（Binding、事务 ID、XOR 地址、ICE 属性）/ TURN（Allocate/Refresh/Send/Data/CreatePermission/ChannelBind）/ QUIC（长/短头部、版本与连接 ID，不解密）；未知载荷可经本机 `tshark` 兜底（可选、懒加载）；HTTP/3（需 QUIC 解密）/ gRPC / DTLS / RTP 等解析器为规划项 |
| 存储与查询 | SQLite（WAL）会话库、FTS5 全文检索、过滤表达式、流/HTTP 事务视图、协议树详情 |
| 日志与诊断 | 统一日志管道（`LogPipeline`：级别过滤 → 脱敏 → 采样 → 异常指纹聚合 → 扇出，队列溢出限频自记 `DIA-2002`）；文件日志落点（`FileLogSink`：UTF-8 无 BOM、10 MB × 3 轮转，落库目录 `logs/`）；内存环形日志与诊断包导出；模块日志门面 `ModuleLogContext`（最小级别、结构化字段、围绕会话/流/包/交换/设备的 AsyncLocal 作用域） |
| 导入导出 | 导入 `pcap` / `pcapng` / `har`（HAR 会重放为可解析流量）；导出 `pcapng` / `har` / `json` / `csv` / `curl` / `md`；单包/流载荷可导出为 Hex / Base64 / 原始字节 / 文本（CLI `packet --export` / `follow --export`、桌面字节视图右键「导出包载荷」） |
| 桌面 UI | 三通道四视图工作台（抓包工作台·网卡 / 应用抓包 / Web 抓包）、归属诊断（组件状态 / 计数 / 流归属表 TopFlows / 建议 / 导出诊断包 / 组件指南，目标条「归属诊断」chip 直达）、会话管理、协议工具箱、配置中心、微信与小程序工作台（合规授权门控、包导入/解包、产物文件只读预览与删除；手写 MVVM，Avalonia + TKCode.Arc 主题，13 个界面服务：调度 / 导航 / 弹窗 / 通知 / 忙碌 / 主题 / 面板 / 剪贴板 / 文件选择 / 快捷键 / 本地化 / 浮层 / 错误呈现）；详情坞含「协议树 / 字节」双页签，字节查看器支持行号与字节序号标尺、每行 8/16/32 字节、查找（`Ctrl+F` / `F3` / `Esc`）、编码与大小写、偏移基数、多来源（原始帧 / 载荷 / 重组流 / 明文 / 改包预览）、协议分区与填充区色带、选区备注（跨窗跳转）、`.bin` 导出、逐字节悬停提示、选区右键菜单与可拖拽调宽（宽度与面板显隐记忆）；新增「面板工作台」页（7 组 21 面板、分组折叠与显隐记忆、能力 / 模块门控，布局由 Kernel `WorkspaceLayoutService` 落 `config/workspace.json`，切换与不可用记 `WKS-1001` / `WKS-2002`；21 面板全部为真实内容——详情 / 封包 / 主页 / 流量统计 / 封包比对 / 日志 / 工具箱 / 解码器 / 取值器 / 发送器 / HTTP 发送器，拦截 / 修改 / 回复 / 重定向 4 个读写真实规则存储的规则面板，API（只读 GET 端点 + 可选 Token + 请求日志）/ MCP（JSON-RPC 2.0 只读工具 + `mcp.json` 片段）/ 更新（渠道切换 / 检查更新 / 计划 / 回滚 / 热插拔列表）3 个本地服务面板，AI Provider（OpenAI 兼容 / DeepSeek / 本地 Ollama / 自定义，Key 只回是否已设、测试连接失败或断路器打开降级离线记 `AI-2001`；服务层 `AssistantEngine` 问答 / 诊断 / 过滤建议与 8 个只读工具），以及 WebHook / 转发器（启停、地址与预算校验、测试、接管域互斥与一键恢复内置规则、规则表与导入导出、丢弃计数，事件码 `HOK-*` / `FWD-*`）），字节查看器由自绘 `HexTextView` 按可见行虚拟渲染（`HexViewLayout` 纯函数）；通道工具栏「追踪流」打开追踪流窗口（TCP 重组文本 / UDP 数据报 / Hex 转储），筛选栏支持显示过滤表达式（按查询层重算包表）；滚动增量拉取，抓包线程不碰 UI；抓包页增代理端口输入、代理/系统代理开关与安装根证书入口，会话管理页增「全部/抓包/代理」模式筛选与模式列（进入页面自动刷新列表，搜索结果点击联动详情坞，包表与 Web 事务行右键菜单含「改包 / 封包…」）；非通道页页脚通道标签沿用最近一次抓包通道，清空 / 筛选后工具栏「已捕获 · 已显示」即时刷新；改包对话框按会话模式（应用 / 代理）在封包回执中提前提示回抓不命中原因与替代做法；抓包工作台视图栏右侧含最近 60 秒流量趋势条（每秒包 / 字节柱条与当前速率，悬停显示峰值），数据包 / 会话表表头可点击排序（升序 → 降序 → 取消，仅视图，不改数据与序号）；数据包面板「源归属地 / 目的归属地」列接入内置离线 IPv4 国家库（iptoasn-country，PDDL-1.0，公网 IP 显示国家码 + 中文国名，如 CN 中国 / US 美国 / SG 新加坡，国家统计按真实国家聚合） |
| 协议工具箱 | 37 项工具全部已实现（Hex/文本、Base64、URL、JSON 格式化、TCP/UDP 校验和、端口服务、TLS 套件/QUIC 版本、DNS 名编码、IPv4 头解析、ARP 解析、VLAN、EtherType、MAC OUI、子网计算、ICMP、分片偏移、RTT 估算、DNS 记录类型/标志位、证书、SNI 提取、密钥日志校验、QUIC 版本、JWT、Cookie、curl、HTTP/2 帧、WS 帧/掩码还原、JSON-RPC、DoH 构造、序列号分析、流重组视图、CID 解析、Protobuf、gRPC、脚本解码草稿），全部本地离线计算 |

## 环境要求

- **.NET SDK 10.0.403+**（见 `global.json`，`rollForward: latestFeature`）
- **Windows**（桌面宿主与 Npcap/ETW 路径）；CLI、内核与服务层为跨平台代码（CI 在 Windows / Linux 双平台验证）
- 实时抓包需要 **Npcap**（用户自行安装，本项目不打包、不再分发）
- 可选：本机 `tshark`（设置 `NETLENS_TSHARK` 或加入 PATH），用于未知协议兜底解析

## 构建与测试

```powershell
dotnet build NetLens.sln -c Release
dotnet test  NetLens.sln -c Release
```

产物统一输出到 `artifacts/bin/<项目名>/release/`（`UseArtifactsOutput`）。
Release 配置开启 `TreatWarningsAsErrors` + `latest-recommended` 分析器，编译零警告是硬要求。

### 应用图标

可执行文件图标由 `tools/gen-app-icon.py`（纯标准库，无第三方依赖）生成：`assets/netlens.ico`（16/24/32/48/64/128/256 多尺寸）与 `assets/netlens.png`（256×256，Avalonia 窗口图标）。
`NetLens.UI` / `NetLens.Cli` / `NetLens.PluginHost` 通过 `<ApplicationIcon>` 嵌入 `.ico`，桌面主窗口从 `AvaloniaResource` 加载 PNG。

### 持续集成与发布

- **CI**（`.github/workflows/ci.yml`）：`cli` / `main` 推送与 PR 触发，在 `windows-latest` 与 `ubuntu-latest` 上执行 `dotnet restore` → `dotnet build -c Release` → `dotnet test -c Release --no-build`；全链路性能 / GC / 延迟指标写入 Job Summary 并作为 artifact 上传。macOS 测试因托管 runner 资源 / 耗时暂缓（先跳过）。
- **Release**（`.github/workflows/release.yml`）：推送 `v*` 标签或手动触发（`workflow_dispatch`，默认版本 `v3.131`），为 `win-x64` / `linux-x64` / `osx-x64` / `osx-arm64` 发布自包含的桌面宿主 + CLI + 插件宿主，并创建 GitHub Release 附上压缩包。

## 使用

### 命令行

```powershell
$cli = "artifacts/bin/NetLens.Cli/release/NetLens.Cli.exe"

& $cli --help                       # 命令一览（支持别名与无歧义前缀，如 ls / cap）
& $cli capture --list               # 列出可抓包接口
& $cli capture --iface auto --duration 10 --bpf "tcp port 80"
& $cli capture --iface 10 --app curl --children --duration 15
& $cli list                         # 会话列表
& $cli show 1 --limit 20            # 包列表
& $cli packet 1                     # 协议树详情
& $cli flows 1 ; & $cli exchanges 1 --method GET
& $cli export 1 out.har --format har
& $cli packet 4 --export payload.hex --format hex   # 导出单包传输层载荷（hex/base64/raw/text）
& $cli follow 1 1 --export req.txt --format text    # 导出流单方向重组载荷（默认 forward，可用 --dir reverse）
& $cli import samples/demo.pcap --name demo
& $cli search "payload 关键字" --proto http --mode substring
& $cli cert --install             # 生成并信任根 CA（--machine 为机器范围，--export 导出 PEM）
& $cli wx consent                  # 微信/小程序合规确认（--revoke 撤回授权）
& $cli wx import pkg.wxapkg --appid wx0123456789abcdef
& $cli wx unpack <packageId>       # 解包（V1MMWX 缺省沿用导入 appid；--overwrite 覆盖产物目录）
& $cli wx files <packageId> ; & $cli wx cat <packageId> --file app.js
& $cli wx delete <packageId>
& $cli capture --iface auto --proxy 8888 --system-proxy --duration 30   # 随抓包启动代理并接管系统代理
```

### 桌面

```powershell
dotnet run --project src/NetLens.UI -c Release
# 或指定数据库：artifacts/bin/NetLens.UI/release/NetLens.UI.exe --db D:\data\netlens.db
```

数据库路径解析顺序：`--db <path>` → 环境变量 `NETLENS_DB` → `%LOCALAPPDATA%\NetLens\netlens.db`。

## 项目结构

```
src/
  NetLens.Kernel/               内核：模型、契约、池化、时间/序号原语（零三方依赖）
  NetLens.Modules.Capture/      抓包源（Npcap/文件/HAR 回放）与归属过滤
  NetLens.Modules.Dissection/   协议解析器与解析管线
  NetLens.Modules.Storage/      SQLite 会话库、pcapng/HAR/JSON/CSV/curl/Markdown 读写与载荷转储（Hex/Base64/Raw/Text）
  NetLens.Modules.Filtering/    过滤表达式与搜索索引
  NetLens.Modules.Flows/        流与 HTTP 事务重组
  NetLens.Modules.WeChat/       微信小程序包（wxapkg / V1MMWX）读取、解密画像与解包
  NetLens.Modules.Classification/ 应用协议分类与风险判定
  NetLens.Modules.TShark/       未知协议 tshark 兜底（可选）
  NetLens.Modules.Plugins/      插件发现 / 权限授权 / 声明式与进程内装载器 / 卸载回滚（可选懒加载）
  NetLens.Modules.Proxy/        本地 HTTP/SOCKS5 代理、HTTPS MITM 与 CA 管理
  NetLens.Modules.Realtime/     实时媒体（WebRTC / SRTP 密钥来源与会话存储）
  NetLens.Modules.Rules/        规则存储、重写引擎、断点管理与请求直接回包
  NetLens.Modules.Update/       更新检查、下载校验与热插拔协调
  NetLens.Modules.Ai/           AI Provider 目录、OpenAI 兼容调用、断路器与只读工具注册（可选懒加载）
  NetLens.Modules.Automation/   自动化：WebHook / 转发器分发、互斥门、配额与规则存储（可选懒加载）
  NetLens.Modules.Knowledge/    包知识助手：内嵌离线知识库、特性匹配、离线问答与引用校验（可选懒加载）
  NetLens.Services/             领域服务与协议工具箱
  NetLens.Application/          用例与 DTO（唯一对外能力面）
  NetLens.Cli/                  命令行宿主
  NetLens.UI/                   桌面宿主（Avalonia 12.1.6 + TKCode.Arc 1.1.0）
tests/                          15 个测试工程（单元 + 端到端 + 全链路 + 架构守护）
assets/                         netlens.ico / netlens.png（由 tools/gen-app-icon.py 生成）
docs/                           架构、UI 规范、UI 描述层（ui-spec）、依赖选型、事件码等设计文档
docs/ui-spec/                   UI 描述层（客户端 UI 实现契约入口 README.md；生成物禁止手改）
docs/ui-prototype/              UI 演示层（HTML 原型，非规范、不参与构建）
docs/adr/                       架构决策记录
reports/                        项目完整度报告与全链路测试 / 性能审计报告
tools/                          doc-lint、应用图标生成、GeoIP 库构建等脚本
```

依赖方向由 `NetLens.Architecture.Tests` 守护：`UI → Application → Services → Modules.* → Kernel`，反向引用会让构建失败。

## 文档

| 文档 | 内容 |
|---|---|
| [docs/架构设计-v2-内核模块服务应用UI.md](docs/架构设计-v2-内核模块服务应用UI.md) | 分层、拓扑、契约、版本记录（主文档） |
| [docs/UI设计与交互规范-v3.8.md](docs/UI设计与交互规范-v3.8.md) | 桌面/移动界面规范、MVVM 与 Arc 接入 |
| [docs/功能归属总表.md](docs/功能归属总表.md) | F01–F345 功能与层级归属 |
| [docs/事件码总表.md](docs/事件码总表.md) | 事件码与失败策略 |
| [docs/架构审计报告-v3.9.md](docs/架构审计报告-v3.9.md) | 架构审计与复核（当前内容 v6.45：完整度、文档一致性、遗留项） |
| [docs/依赖选型预研与依据.md](docs/依赖选型预研与依据.md) | 依赖与许可证依据（A/B/C 证据等级） |
| [docs/adr/](docs/adr) | 架构决策记录（桌面技术栈、Arc 接入） |
| [docs/ui-spec/](docs/ui-spec) | UI 描述层：客户端 UI 实现契约（页面 / 面板 / 动作 / 字段 / 反误判；`node tools/ui-spec.js --check` 校验） |
| [docs/ui-prototype/](docs/ui-prototype) | UI 演示层：HTML 交互原型（非规范、不参与构建与发布；实现客户端 UI 前先读 `docs/ui-spec/README.md`） |
| [reports/全链路测试与性能审计报告-2026-12-31.md](reports/全链路测试与性能审计报告-2026-12-31.md) | 全链路测试、性能 / 线程调度 / 安全 / 并发 / GC / 延迟审计与实测指标 |

`docs/` 中描述的能力远多于当前代码实现；主文档 §2.1 模块表已增「落地状态」列，§5 服务表与 §6.1 用例表标明规划/已落地口径（当前：模块工程 23 个（已落地 17 / 部分 6 / 规划 0）、服务 38 + UI 8 = 46（核心 38/38 已落地 + UI 领域服务 8）、用例文档口径 53 + 11 = 64（`Application/UseCases` 实测 54 个 UseCase 类）、功能档位 133 已落地 / 208 部分 / 4 规划（折算 68.7%）），差异与复核见《架构审计报告》§9–§38；以代码与测试为准确认实际范围。

## 贡献与安全

- 提交前请阅读 [CONTRIBUTING.md](.github/CONTRIBUTING.md)：`dotnet build -c Release` 零警告、`dotnet test` 全绿。
- 安全问题请按 [SECURITY.md](.github/SECURITY.md) 私下报告，不要开公开 issue。

## 许可证与合规

本项目以 [MIT](LICENSE) 发布，**不购买任何商业许可 / OEM**。

- Npcap：仅要求用户自行安装，**永不打包、不再分发**。
- tshark：仅作为本机外部可选工具调用，不打包。
- 抓包与解密仅限**你拥有或已获得明确授权**的流量。请在合法用途下使用本工具，使用者自行承担合规责任。
