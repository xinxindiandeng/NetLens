namespace NetLens.Application.Dto;

/// <summary>应用候选的运行实例 DTO。</summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="Name">可执行文件名（如 <c>chrome.exe</c>）。</param>
/// <param name="Path">完整路径（无权限或系统伪进程时为 <c>null</c>）。</param>
/// <param name="HasWindow">实例是否有可见顶层窗口（不读取窗口标题）。</param>
/// <param name="IsElevated">实例是否以管理员提升态运行。</param>
public sealed record AppCandidateInstanceDto(
    int Pid,
    string Name,
    string? Path,
    bool HasWindow = false,
    bool IsElevated = false);

/// <summary>按 AppIdentity 聚合后的应用候选 DTO（多开实例合并）。</summary>
/// <param name="AppId">应用身份（由 <c>AppIdentityFactory</c> 唯一生成）。</param>
/// <param name="Name">规范化应用名（去 <c>.exe</c>、小写）。</param>
/// <param name="Path">首个可读实例的完整路径。</param>
/// <param name="Instances">运行中实例快照（按 PID 升序）。</param>
/// <param name="Publisher">发布者（文件版本公司名；读不到时为 <c>null</c>）。</param>
/// <param name="HasWindow">是否至少一个运行实例有可见顶层窗口。</param>
/// <param name="IsElevated">是否至少一个运行实例以管理员提升态运行。</param>
public sealed record AppCandidateDto(
    string AppId,
    string Name,
    string? Path,
    IReadOnlyList<AppCandidateInstanceDto> Instances,
    string? Publisher = null,
    bool HasWindow = false,
    bool IsElevated = false);

/// <summary>应用候选列表 DTO：附带平台进程目录可用性与不可用原因。</summary>
/// <param name="Items">按名称、路径、AppId 排序的应用候选。</param>
/// <param name="Available">进程枚举能力是否可用。</param>
/// <param name="UnavailableReason">不可用原因。</param>
public sealed record AppCandidateListDto(
    IReadOnlyList<AppCandidateDto> Items,
    bool Available,
    string? UnavailableReason);

/// <summary>单个应用下按 PID 的实例归属汇总 DTO（仅请求实例明细时填充）。</summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="PacketCount">归属到该实例的包数。</param>
/// <param name="ByteCount">归属到该实例的字节数。</param>
public sealed record AppCaptureInstanceSummaryDto(int Pid, long PacketCount, long ByteCount);

/// <summary>单应用归属汇总 DTO。</summary>
/// <param name="AppId">应用身份。</param>
/// <param name="Name">进程可执行文件名。</param>
/// <param name="Path">完整路径（不可得时为 <c>null</c>）。</param>
/// <param name="Pids">出现过的 PID（升序去重）。</param>
/// <param name="PacketCount">包数。</param>
/// <param name="ByteCount">捕获字节数。</param>
/// <param name="FlowCount">流数（按流 ID 去重）。</param>
/// <param name="HighConfidencePackets">高置信归属包数（Exact/High）。</param>
/// <param name="InferredConfidencePackets">推断归属包数（Inferred）。</param>
/// <param name="Instances">实例明细（未请求时为空）。</param>
public sealed record AppCaptureAppSummaryDto(
    string AppId,
    string Name,
    string? Path,
    IReadOnlyList<int> Pids,
    long PacketCount,
    long ByteCount,
    int FlowCount,
    long HighConfidencePackets,
    long InferredConfidencePackets,
    IReadOnlyList<AppCaptureInstanceSummaryDto> Instances);

/// <summary>会话归属统计 DTO。</summary>
/// <param name="PacketCount">会话包总数。</param>
/// <param name="AttributedPackets">带归属包数。</param>
/// <param name="UnattributedPackets">无归属包数。</param>
/// <param name="HighConfidencePackets">高置信包数。</param>
/// <param name="InferredConfidencePackets">推断包数。</param>
/// <param name="UnattributedRatio">未归属率（0–1）。</param>
public sealed record AttributionStatsDto(
    long PacketCount,
    long AttributedPackets,
    long UnattributedPackets,
    long HighConfidencePackets,
    long InferredConfidencePackets,
    double UnattributedRatio);

/// <summary>会话应用抓包汇总 DTO（应用维度统计 + 总体归属 + 提示）。</summary>
/// <param name="SessionId">会话 ID。</param>
/// <param name="Apps">应用汇总（按包数降序）。</param>
/// <param name="Stats">总体归属统计。</param>
/// <param name="Warnings">只读提示（如无归属数据）。</param>
public sealed record AppCaptureSummaryDto(
    long SessionId,
    IReadOnlyList<AppCaptureAppSummaryDto> Apps,
    AttributionStatsDto Stats,
    IReadOnlyList<string> Warnings);

/// <summary>应用抓包目标 DTO（身份目标或固定进程实例）。</summary>
/// <param name="AppId">应用身份（由 <c>AppIdentityFactory</c> 唯一生成）。</param>
/// <param name="Name">名称目标（规范化进程名，不含 <c>.exe</c>）；路径/固定实例目标可为 <c>null</c>。</param>
/// <param name="Path">路径目标（规范化小写完整路径）；名称/固定实例目标可为 <c>null</c>。</param>
/// <param name="Pid">固定实例的 PID；为空表示按应用身份匹配（含未来新实例）。</param>
/// <param name="StartTimeUtcTicks">固定实例的启动时间（UTC ticks，拦截 PID 复用）。</param>
/// <param name="Label">用户选择器原文（展示与提示用）。</param>
/// <param name="IsPinned">是否为固定进程实例目标。</param>
public sealed record AppTargetDto(
    string AppId,
    string? Name,
    string? Path,
    int? Pid,
    long? StartTimeUtcTicks,
    string? Label,
    bool IsPinned);

/// <summary>会话应用抓包范围 DTO（不可变范围的投影）。</summary>
/// <param name="Targets">包含目标。</param>
/// <param name="Excludes">排除目标（为空表示无排除项）。</param>
/// <param name="IncludeChildren">是否包含目标进程的子进程树。</param>
public sealed record CaptureScopeDto(
    IReadOnlyList<AppTargetDto> Targets,
    IReadOnlyList<AppTargetDto> Excludes,
    bool IncludeChildren);

/// <summary>会话中目标热更新结果 DTO。</summary>
/// <param name="SessionId">会话 ID。</param>
/// <param name="Scope">已生效的新范围。</param>
/// <param name="UpdatedAtUtc">生效时间（UTC）。</param>
public sealed record CaptureScopeUpdateDto(
    long SessionId,
    CaptureScopeDto Scope,
    DateTimeOffset UpdatedAtUtc);

/// <summary>归属诊断 DTO（设置/诊断页；只读、不展示包载荷）。</summary>
/// <param name="Platform">运行平台（OS 版本 + 进程位数）。</param>
/// <param name="CapturePath">当前抓包/归属实现路径。</param>
/// <param name="WinDivertAvailable">WinDivert 驱动是否可用（当前版本未接入，恒为 <c>false</c>）。</param>
/// <param name="WinDivertFlowAvailable">WinDivert FLOW/SOCKET 每包归属是否可用（当前版本未接入，恒为 <c>false</c>）。</param>
/// <param name="NpcapAvailable">Npcap（wpcap.dll）是否可用。</param>
/// <param name="EtwAvailable">ETW 归属兜底是否可用。</param>
/// <param name="FlowFilterMode">当前过滤模式描述。</param>
/// <param name="FlowTableSize">活动会话流归属表（连接归属历史缓存）条目数。</param>
/// <param name="UnknownRate">未归属率（0–1）。</param>
/// <param name="DroppedByScope">活动会话范围外丢弃包数。</param>
/// <param name="PendingOverflows">Pending 队列溢出数（当前同步判定无 Pending 队列，恒为 0）。</param>
/// <param name="Hints">可操作建议（安装 Npcap / 提权启用 ETW / 检查未归属率等）。</param>
/// <param name="DroppedUnresolved">活动会话未解析丢弃包数（v3.57 加性）。</param>
/// <param name="EtwFallback">活动会话 ETW 推断兜底端次数（v3.57 加性）。</param>
/// <param name="KeptPackets">活动会话保留的目标包数（v3.57 加性）。</param>
/// <param name="IsCapturing">诊断针对的会话是否正在抓包（v3.57 加性）。</param>
/// <param name="SessionId">诊断针对的会话 ID（未指定为 <c>null</c>；v3.57 加性）。</param>
/// <param name="ConnectionTableAvailable">系统连接表是否可用（v3.57 加性）。</param>
/// <param name="CatalogAvailable">应用目录是否可用（v3.57 加性）。</param>
public sealed record AttributionDiagnosticsDto(
    string Platform,
    string CapturePath,
    bool WinDivertAvailable,
    bool WinDivertFlowAvailable,
    bool NpcapAvailable,
    bool EtwAvailable,
    string FlowFilterMode,
    int FlowTableSize,
    double UnknownRate,
    long DroppedByScope,
    long PendingOverflows,
    IReadOnlyList<string> Hints,
    long DroppedUnresolved = 0,
    long EtwFallback = 0,
    long KeptPackets = 0,
    bool IsCapturing = false,
    long? SessionId = null,
    bool ConnectionTableAvailable = false,
    bool CatalogAvailable = false);

/// <summary>流归属表快照行（诊断页 TopFlows；只读）。</summary>
/// <param name="FlowKey">有向流键展示文本（如 <c>tcp 10.0.0.1:5000 -&gt; 10.0.0.2:443</c>）。</param>
/// <param name="Pid">归属进程 PID。</param>
/// <param name="InstanceKey">进程实例标识（当前为 <c>pid:&lt;PID&gt;</c>）。</param>
/// <param name="Source">归属来源（<c>WindowsTcpTable</c> / <c>WindowsUdpTable</c> / <c>EtwKernelNetwork</c> 等）。</param>
/// <param name="Confidence">归属置信度（<c>High</c> / <c>Inferred</c> 等）。</param>
/// <param name="UpdatedAt">该归属最近一次命中/写入时间（UTC）。</param>
public sealed record FlowOwnerRowDto(
    string FlowKey,
    int Pid,
    string InstanceKey,
    string Source,
    string Confidence,
    DateTimeOffset UpdatedAt);

/// <summary>归属诊断结果 DTO：诊断快照 + 流归属表快照（TopFlows）。</summary>
/// <param name="Diagnostics">诊断快照。</param>
/// <param name="TopFlows">流归属表快照（按最近写入时间降序，最多请求条数）。</param>
public sealed record AttributionDiagnosticsReportDto(
    AttributionDiagnosticsDto Diagnostics,
    IReadOnlyList<FlowOwnerRowDto> TopFlows);
