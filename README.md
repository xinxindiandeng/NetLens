# NetLens

[![CI](https://github.com/xinxindiandeng/NetLens/actions/workflows/ci.yml/badge.svg)](https://github.com/xinxindiandeng/NetLens/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

NetLens 是一个面向 Windows 的抓包与流量分析工具，提供**命令行**与**桌面（Avalonia + TKCode.Arc）**两个宿主。
核心按「内核 → 模块 → 服务 → 应用层 → UI」五层拆分，业务规则全部落在用例层，视图层零业务逻辑。

## 已实现能力

| 领域 | 能力 |
|---|---|
| 实时抓包 | 网卡列表与选择、BPF 过滤、包数上限/时长上限、实时包表与增量刷新、按应用（PID/进程名/路径）定向抓包 |
| 归属判定 | 用户态连接表 + 进程快照归属，连接表缺失时用 ETW（NT Kernel Logger TcpIp）兜底，短连接尾部包走归属历史缓存 |
| 解析 | 内置 15 个解析器：Ethernet / VLAN / Linux SLL / Null Loopback / IPv4 / IPv6 / TCP / UDP / ICMP / ARP / DNS / HTTP/1.1 / TLS（记录头、握手、SNI、ALPN，仅明文不解密） / HTTP/2（明文前言、帧头帧体、HPACK 静态表） / QUIC（长/短头部、版本与连接 ID，不解密）；未知载荷可经本机 `tshark` 兜底（可选、懒加载）；HTTP/3（需 QUIC 解密）/ WebSocket / gRPC 等解析器为规划项 |
| 存储与查询 | SQLite（WAL）会话库、FTS5 全文检索、过滤表达式、流/HTTP 事务视图、协议树详情 |
| 导入导出 | 导入 `pcap` / `pcapng` / `har`（HAR 会重放为可解析流量）；导出 `pcapng` / `har` / `json` / `csv` |
| 桌面 UI | 三通道四视图工作台（抓包工作台·网卡 / 应用抓包 / Web 抓包）、归属诊断、会话管理、协议工具箱、配置中心与微信占位页（手写 MVVM，Avalonia + TKCode.Arc 主题，13 个界面服务：调度 / 导航 / 弹窗 / 通知 / 忙碌 / 主题 / 面板 / 剪贴板 / 文件选择 / 快捷键 / 本地化 / 浮层 / 错误呈现）；详情坞含「协议树 / 字节」双页签，字节查看器支持行号与字节序号标尺、每行 8/16/32 字节、查找（`Ctrl+F` / `F3` / `Esc`）、编码与大小写、偏移基数、多来源（原始帧 / 载荷 / 重组流 / 明文 / 改包预览）、协议分区与填充区色带、选区备注（跨窗跳转）、`.bin` 导出、逐字节悬停提示、选区右键菜单与可拖拽调宽（宽度与面板显隐记忆）；新增「面板工作台」页（7 组 20 面板、分组折叠与显隐记忆、能力 / 模块门控，布局由 Kernel `WorkspaceLayoutService` 落 `config/workspace.json`，切换与不可用记 `WKS-1001` / `WKS-2002`；20 面板中 9 个为真实内容、拦截/修改/回复/重定向 4 个为可操作的本地草稿规则壳、其余 7 个按门控提示原因），字节查看器由自绘 `HexTextView` 按可见行虚拟渲染（`HexViewLayout` 纯函数）；通道工具栏「追踪流」打开追踪流窗口（TCP 重组文本 / UDP 数据报 / Hex 转储），筛选栏支持显示过滤表达式（按查询层重算包表）；滚动增量拉取，抓包线程不碰 UI |
| 协议工具箱 | 37 项工具全部已实现（Hex/文本、Base64、URL、JSON 格式化、TCP/UDP 校验和、端口服务、TLS 套件/QUIC 版本、DNS 名编码、IPv4 头解析、ARP 解析、VLAN、EtherType、MAC OUI、子网计算、ICMP、分片偏移、RTT 估算、DNS 记录类型/标志位、证书、SNI 提取、密钥日志校验、QUIC 版本、JWT、Cookie、curl、HTTP/2 帧、WS 帧/掩码还原、JSON-RPC、DoH 构造、序列号分析、流重组视图、CID 解析、Protobuf、gRPC、脚本解码草稿），全部本地离线计算 |

## 环境要求

- **.NET SDK 10.0.404+**（见 `global.json`，`rollForward: latestPatch`）
- **Windows**（桌面宿主与 Npcap/ETW 路径；内核与服务层为跨平台代码）
- 实时抓包需要 **Npcap**（用户自行安装，本项目不打包、不再分发）
- 可选：本机 `tshark`（设置 `NETLENS_TSHARK` 或加入 PATH），用于未知协议兜底解析

## 构建与测试

```powershell
dotnet build NetLens.sln -c Release
dotnet test  NetLens.sln -c Release
```

产物统一输出到 `artifacts/bin/<项目名>/release/`（`UseArtifactsOutput`）。
Release 配置开启 `TreatWarningsAsErrors` + `latest-recommended` 分析器，编译零警告是硬要求。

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
& $cli import samples/demo.pcap --name demo
& $cli search "payload 关键字" --proto http --mode substring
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
  NetLens.Modules.Storage/      SQLite 会话库、pcapng/HAR/JSON/CSV 读写
  NetLens.Modules.Filtering/    过滤表达式与搜索索引
  NetLens.Modules.Flows/        流与 HTTP 事务重组
  NetLens.Modules.Classification/ 应用协议分类与风险判定
  NetLens.Modules.TShark/       未知协议 tshark 兜底（可选）
  NetLens.Services/             领域服务与协议工具箱
  NetLens.Application/          用例与 DTO（唯一对外能力面）
  NetLens.Cli/                  命令行宿主
  NetLens.UI/                   桌面宿主（Avalonia 12.1.6 + TKCode.Arc 1.1.0）
tests/                          10 个测试工程（单元 + 端到端 + 架构守护）
docs/                           架构、UI、依赖选型、事件码等设计文档
docs/adr/                       架构决策记录
```

依赖方向由 `NetLens.Architecture.Tests` 守护：`UI → Application → Services → Modules.* → Kernel`，反向引用会让构建失败。

## 文档

| 文档 | 内容 |
|---|---|
| [docs/架构设计-v2-内核模块服务应用UI.md](docs/架构设计-v2-内核模块服务应用UI.md) | 分层、拓扑、契约、版本记录（主文档） |
| [docs/UI设计与交互规范-v3.8.md](docs/UI设计与交互规范-v3.8.md) | 桌面/移动界面规范、MVVM 与 Arc 接入 |
| [docs/功能归属总表.md](docs/功能归属总表.md) | F01–F334 功能与层级归属 |
| [docs/事件码总表.md](docs/事件码总表.md) | 事件码与失败策略 |
| [docs/依赖选型预研与依据.md](docs/依赖选型预研与依据.md) | 依赖与许可证依据（A/B/C 证据等级） |
| [docs/adr/](docs/adr) | 架构决策记录（桌面技术栈、Arc 接入） |
| [docs/ui-prototype/](docs/ui-prototype) | HTML 交互原型（仅原型，不参与构建与发布） |

`docs/` 中描述的能力远多于当前代码实现，未实现项在文档中以「规划」「预留」标注；以代码与测试为准确认实际范围。

## 贡献与安全

- 提交前请阅读 [CONTRIBUTING.md](.github/CONTRIBUTING.md)：`dotnet build -c Release` 零警告、`dotnet test` 全绿。
- 安全问题请按 [SECURITY.md](.github/SECURITY.md) 私下报告，不要开公开 issue。

## 许可证与合规

本项目以 [MIT](LICENSE) 发布，**不购买任何商业许可 / OEM**。

- Npcap：仅要求用户自行安装，**永不打包、不再分发**。
- tshark：仅作为本机外部可选工具调用，不打包。
- 抓包与解密仅限**你拥有或已获得明确授权**的流量。请在合法用途下使用本工具，使用者自行承担合规责任。
