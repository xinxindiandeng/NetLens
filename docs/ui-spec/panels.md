<!-- 生成文件：node tools/ui-spec.js 自动生成，请勿手改 -->
# 面板目录（原型 PANEL_DEFS → 客户端落点）

> **层级**：描述层 · 规范（`docs/ui-spec/`）｜**来源**：`docs/ui-prototype/js/data/panel-data.js` 的 `PANEL_DEFS`（原型 v3.25，UI 演示层）
> **用途**：在原型里看到某个右侧功能坞 / 工具菜单面板，来这里查它属于哪个通道、哪个分组、以什么承载面打开（右侧功能坞还是弹窗）、移动端是否可用、客户端由谁实现。
> **边界**：原型 63 个面板是「三通道演示目录」（Wireshark / easytshark / FatbeansCreater / Reqable 风格）；客户端 `WorkspacePanelCatalog.cs` 实际注册了 23 个面板（§26.4）。
> **承载面（§26.3.1，原型 v3.25）**：`dock` = 右侧功能坞（内容少：只读表 / 少量开关）；`dialog` = 模态弹窗（内容多且复杂：多页签、长文本 / 大段输出、列表 + 编辑 / 发送复合、并排对照）。`dialog` 面板**不要**塞进右侧功能坞；移动端没有右侧功能坞与弹窗，一律全屏 Sheet。
> 「客户端对应」列只是映射提示，**冲突时以 `src/NetLens.UI/WorkspacePanelCatalog.cs` 为准**；「—」= 原型演示面板，客户端当前没有同名注册面板。

## 统计

| 项 | 值 |
|---|---|
| 原型面板总数 | 63 |
| 分组 分类管理（`classify`） | 12 |
| 分组 分析（`analyze`） | 12 |
| 分组 改写（`modify`） | 10 |
| 分组 发送（`send`） | 7 |
| 分组 服务（`service`） | 13 |
| 分组 工具（`tool`） | 9 |
| 通道 三通道共用（`ch=all`） | 4 |
| 通道 网卡通道（`ch=nic`） | 19 |
| 通道 应用通道（`ch=app`） | 21 |
| 通道 Web 通道（`ch=web`） | 19 |
| 移动端可用（`mobile:true`） | 13 |
| 承载面 · 右侧功能坞（`dock`） | 34 |
| 承载面 · 模态弹窗（`dialog`） | 29 |
| 客户端已注册（可映射到 src 面板） | 26（去重后 17 个客户端面板） |

## 通道与分组对照

| 分组 key | 名称 | 说明 |
|---|---|---|
| `classify` | 分类管理 | 分类管理（列表 / 会话 / 统计总览） |
| `analyze` | 分析 | 分析（统计 / 比对 / 取值 / 专家 / 追踪） |
| `modify` | 改写 | 改写（拦截 / 修改 / 回复 / 重定向） |
| `send` | 发送 | 发送（构造发送 / 重放 / HTTP / 方案 / 集合） |
| `service` | 服务 | 服务（网卡 / 代理 / 证书 / API / MCP / WebHook / 转发） |
| `tool` | 工具 | 工具（解码器 / 工具箱 / 脚本 / 导入导出 / 代码生成） |

## 三通道共用（`ch=all`，4 个）

| 面板 id | 标题 | 分组 | 承载面 | 移动端 | 客户端对应（面板 id / 文件） | 备注 |
|---|---|---|---|---|---|---|
| `detail` | 详情 | classify | 功能坞（dock） | 是 | `detail` · `src/NetLens.UI/PanelWorkbenchPage.cs` | 已注册面板 |
| `packet` | 封包 | classify | 弹窗（dialog） | 是 | `packet` · `src/NetLens.UI/PanelWorkbenchPage.cs` | 已注册面板 |
| `toolbox` | 工具箱 | tool | 弹窗（dialog） | 是 | `toolbox` · `src/NetLens.UI/ToolboxPage.cs` | 已注册面板 |
| `log` | 运行日志 | tool | 功能坞（dock） | 是 | `log` · `src/NetLens.UI/LogPanel.cs` | 已注册面板 |

## 网卡通道（`ch=nic`，19 个）

| 面板 id | 标题 | 分组 | 承载面 | 移动端 | 客户端对应（面板 id / 文件） | 备注 |
|---|---|---|---|---|---|---|
| `protocols` | 协议分层 | classify | 功能坞（dock） | 是 | — | 仅原型演示 |
| `endpoints` | 端点统计 | classify | 功能坞（dock） | 是 | — | 仅原型演示 |
| `conv` | 会话与流 | classify | 功能坞（dock） | 否 | — | 仅原型演示 |
| `resolve` | 名称解析 | classify | 功能坞（dock） | 否 | — | 仅原型演示 |
| `expert` | 专家信息 | analyze | 功能坞（dock） | 是 | — | 仅原型演示 |
| `iograph` | 吞吐与 IO | analyze | 功能坞（dock） | 否 | — | 仅原型演示 |
| `protodist` | 协议分布 | analyze | 功能坞（dock） | 否 | — | 仅原型演示 |
| `follow` | 追踪流 | analyze | 弹窗（dialog） | 否 | `—` · `src/NetLens.UI/FollowStreamWindow.cs` | 独立窗口，不是工作台注册面板 |
| `editpkt` | 编辑封包 | modify | 弹窗（dialog） | 否 | `—` · `src/NetLens.UI/PacketModifyDialog.cs` | 改包对话框；注册面板以 WorkspacePanelCatalog 为准 |
| `dedup` | 去重与标注 | modify | 功能坞（dock） | 否 | — | 仅原型演示 |
| `composer` | 构造发送 | send | 弹窗（dialog） | 否 | `composer` · `src/NetLens.UI/ComposerPanel.cs` | 已注册面板 |
| `replay` | 批量重放 | send | 弹窗（dialog） | 否 | — | 仅原型演示 |
| `nic` | 网卡与过滤器 | service | 弹窗（dialog） | 否 | — | 仅原型演示 |
| `geo` | 地址与地理库 | service | 功能坞（dock） | 否 | — | 仅原型演示 |
| `nicca` | 证书与解密 | service | 功能坞（dock） | 否 | `—` · `src/NetLens.UI/TlsCertificateChainWindow.cs` | 证书链窗口（演示映射） |
| `pcap` | 存储与导出 | service | 功能坞（dock） | 否 | — | 仅原型演示 |
| `decoder` | 解码器 | tool | 弹窗（dialog） | 否 | `decoder` · `src/NetLens.UI/DecoderPanel.cs` | 已注册面板 |
| `pcapfile` | 文件与命令行 | tool | 功能坞（dock） | 否 | — | 仅原型演示 |
| `lua` | 插件与脚本 | tool | 功能坞（dock） | 否 | — | 仅原型演示 |

## 应用通道（`ch=app`，21 个）

| 面板 id | 标题 | 分组 | 承载面 | 移动端 | 客户端对应（面板 id / 文件） | 备注 |
|---|---|---|---|---|---|---|
| `applist` | 应用与进程 | classify | 功能坞（dock） | 否 | — | 仅原型演示 |
| `listfilter` | 列表过滤 | classify | 功能坞（dock） | 是 | — | 仅原型演示 |
| `appstats` | 应用流量 | classify | 功能坞（dock） | 否 | — | 仅原型演示 |
| `values` | 取值器 | analyze | 弹窗（dialog） | 否 | `values` · `src/NetLens.UI/ValuesPanel.cs` | 已注册面板 |
| `compare` | 封包比对 | analyze | 弹窗（dialog） | 是 | `compare` · `src/NetLens.UI/ComparePanel.cs` | 已注册面板 |
| `appexpert` | 专家信息 | analyze | 功能坞（dock） | 否 | — | body=`expert`；仅原型演示 |
| `apptime` | 时序与耗时 | analyze | 功能坞（dock） | 否 | — | 仅原型演示 |
| `intercept` | 拦截器 | modify | 弹窗（dialog） | 否 | `intercept` · `src/NetLens.UI/RuleShellPanel.cs` | 已注册面板 |
| `modifier` | 修改器 | modify | 弹窗（dialog） | 否 | `modifier` · `src/NetLens.UI/RuleShellPanel.cs` | 已注册面板 |
| `responder` | 回复器 | modify | 弹窗（dialog） | 否 | `responder` · `src/NetLens.UI/RuleShellPanel.cs` | 已注册面板 |
| `redirect` | 重定向 | modify | 弹窗（dialog） | 否 | `redirect` · `src/NetLens.UI/RuleShellPanel.cs` | 已注册面板 |
| `appsend` | 封包发送 | send | 弹窗（dialog） | 否 | `composer` · `src/NetLens.UI/ComposerPanel.cs` | body=`composer`；body 别名 → composer |
| `http` | HTTP 发送器 | send | 弹窗（dialog） | 否 | `http-composer` · `src/NetLens.UI/ComposerPanel.cs` | 同「HTTP 发送器」，参数配方见 §26.4.6 |
| `scheme` | 发送方案 | send | 弹窗（dialog） | 否 | — | 仅原型演示 |
| `forwarder` | 转发器 | service | 弹窗（dialog） | 否 | `forwarder` · `src/NetLens.UI/ForwarderPanel.cs` | 已注册面板 |
| `proxy2` | 二级代理 | service | 功能坞（dock） | 否 | — | 仅原型演示 |
| `webhook` | WebHook | service | 功能坞（dock） | 是 | `webhook` · `src/NetLens.UI/WebHookPanel.cs` | 已注册面板 |
| `mcp` | AI-MCP | service | 功能坞（dock） | 是 | `mcp` · `src/NetLens.UI/McpPanel.cs` | 已注册面板 |
| `api` | API 与中控 | service | 功能坞（dock） | 是 | `api` · `src/NetLens.UI/ApiPanel.cs` | 已注册面板 |
| `codec` | 编解码插件 | tool | 功能坞（dock） | 否 | — | 仅原型演示 |
| `publish` | 打包与授权 | tool | 功能坞（dock） | 否 | — | 仅原型演示 |

## Web 通道（`ch=web`，19 个）

| 面板 id | 标题 | 分组 | 承载面 | 移动端 | 客户端对应（面板 id / 文件） | 备注 |
|---|---|---|---|---|---|---|
| `websess` | 会话分类 | classify | 功能坞（dock） | 否 | — | 仅原型演示 |
| `webfilter` | 过滤器 | classify | 功能坞（dock） | 是 | — | 仅原型演示 |
| `webws` | WS / SSE 流 | classify | 功能坞（dock） | 否 | — | 仅原型演示 |
| `waterfall` | 时间线与瀑布 | analyze | 功能坞（dock） | 否 | — | 仅原型演示 |
| `webstats` | 状态与耗时 | analyze | 功能坞（dock） | 否 | — | 仅原型演示 |
| `webcompare` | 请求比对 | analyze | 弹窗（dialog） | 否 | `compare` · `src/NetLens.UI/ComparePanel.cs` | body=`compare`；body 别名 → compare |
| `webvalues` | 取值器 | analyze | 弹窗（dialog） | 否 | `values` · `src/NetLens.UI/ValuesPanel.cs` | body=`values`；body 别名 → values |
| `webbreak` | 断点 | modify | 弹窗（dialog） | 否 | `intercept` · `src/NetLens.UI/RuleShellPanel.cs` | body=`intercept`；body 别名 → intercept |
| `webrewrite` | 重写规则 | modify | 弹窗（dialog） | 否 | `modifier` · `src/NetLens.UI/RuleShellPanel.cs` | body=`modifier`；body 别名 → modifier |
| `webmock` | Mock 回复 | modify | 弹窗（dialog） | 否 | `responder` · `src/NetLens.UI/RuleShellPanel.cs` | body=`responder`；body 别名 → responder |
| `webrdr` | 重定向 | modify | 弹窗（dialog） | 否 | `redirect` · `src/NetLens.UI/RuleShellPanel.cs` | body=`redirect`；body 别名 → redirect |
| `webhttp` | HTTP 发送/API 测试 | send | 弹窗（dialog） | 否 | `http-composer` · `src/NetLens.UI/ComposerPanel.cs` | body=`http`；body 别名 → http |
| `collection` | 集合与环境 | send | 弹窗（dialog） | 否 | — | 仅原型演示 |
| `mockserver` | Mock 服务器 | service | 弹窗（dialog） | 否 | — | 仅原型演示 |
| `upstream` | 上游与代理 | service | 功能坞（dock） | 否 | — | 仅原型演示 |
| `webca` | 证书与 HTTPS | service | 功能坞（dock） | 否 | — | 仅原型演示 |
| `webforward` | 转发器 | service | 弹窗（dialog） | 否 | `forwarder` · `src/NetLens.UI/ForwarderPanel.cs` | body=`forwarder`；body 别名 → forwarder |
| `webexport` | 导入导出 | tool | 功能坞（dock） | 否 | — | 仅原型演示 |
| `codegen` | 代码生成 | tool | 弹窗（dialog） | 否 | — | 仅原型演示 |

## 客户端已注册、原型无同名面板（不要因为原型没画就不实现）

| 客户端面板 id | 标题 | 文件 | 说明 |
|---|---|---|---|
| `stats` | 流量统计 | `src/NetLens.UI/PanelWorkbenchPage.cs` | 原型无同名 id；三通道统计散在 protodist / appstats / webstats / iograph |
| `knowledge` | 知识助手 | `src/NetLens.UI/KnowledgePanel.cs` | v3.70 新增，原型未画 |
| `analysis` | AI 分析 | `src/NetLens.UI/AnalysisInsightPanel.cs` | v3.90 新增，原型未画 |
| `ai` | AI Provider | `src/NetLens.UI/AiProviderPanel.cs` | 原型无同名 id；配置入口在原型先用对话框示意 |
| `update` | 更新 | `src/NetLens.UI/UpdatePanel.cs` | 原型无同名 id |
| `home` | 主页 | `src/NetLens.UI/PanelWorkbenchPage.cs` | 原型无同名 id |

> 客户端注册面板全量清单（23 个）见 `src/NetLens.UI/WorkspacePanelCatalog.cs`；分组为 Inspect / Modify / Send / Analyze / Tool / Service / System（§26.3）。
