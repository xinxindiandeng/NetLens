namespace NetLens.Services.Applications;

using NetLens.Kernel.Models;

/// <summary>
/// 归属诊断快照（服务层只读模型）：平台与抓包路径、组件可用性、活动过滤模式、流归属表大小与快照、
/// 未归属率、范围外/未解析丢弃、ETW 兜底次数与可操作建议。由 <c>AppCaptureService.GetDiagnosticsAsync</c> 组装，
/// 应用层映射为 <c>AttributionDiagnosticsDto</c>；不包含包载荷。
/// </summary>
/// <param name="Platform">运行平台（OS 版本 + 进程位数）。</param>
/// <param name="CapturePath">当前抓包/归属实现路径（Windows Npcap 用户态后置过滤 / 非 Windows 仅离线导入等）。</param>
/// <param name="WinDivertAvailable">WinDivert 驱动是否可用（当前版本未接入，恒为 <c>false</c>，用于如实呈现降级路径）。</param>
/// <param name="WinDivertFlowAvailable">WinDivert FLOW/SOCKET 每包归属是否可用（当前版本未接入，恒为 <c>false</c>）。</param>
/// <param name="NpcapAvailable">Npcap（wpcap.dll）是否可用（实时抓包前提）。</param>
/// <param name="EtwAvailable">ETW 归属兜底是否可用（需 Windows + 管理员 + 64 位）。</param>
/// <param name="FlowFilterMode">当前过滤模式描述（未启用 / 系统连接表 High / + ETW 兜底）。</param>
/// <param name="FlowTableSize">活动会话连接归属历史缓存条目数（流归属表大小；无活动应用抓包为 0）。</param>
/// <param name="UnknownRate">未归属率（0–1）：会话已存在时取会话归属汇总的未归属占比；否则取活动过滤器的未解析占比。</param>
/// <param name="DroppedByScope">活动会话范围外丢弃包数（归属命中但不在目标范围）。</param>
/// <param name="PendingOverflows">Pending 队列溢出数（当前同步判定无 Pending 队列，恒为 0，保留字段以对齐诊断口径）。</param>
/// <param name="Hints">可操作建议（安装 Npcap / 以管理员运行启用 ETW / 检查范围与未归属率等）。</param>
/// <param name="DroppedUnresolved">活动会话未解析丢弃包数（端点无法解析或连接表/ETW 均未命中）。</param>
/// <param name="EtwFallback">活动会话经 ETW 时间窗兜底采纳的端次数（置信度 Inferred）。</param>
/// <param name="KeptPackets">活动会话保留的目标包数。</param>
/// <param name="IsCapturing">请求的会话当前是否在抓包中。</param>
/// <param name="SessionId">诊断针对的会话 ID（未指定时为 <c>null</c>）。</param>
/// <param name="ConnectionTableAvailable">系统 TCP/UDP 连接表是否可用（用户态 High 归属来源）。</param>
/// <param name="CatalogAvailable">应用目录（进程枚举）是否可用。</param>
/// <param name="TopFlows">连接归属缓存快照（按最近写入时间降序，最多请求条数；无活动应用抓包时为空）。</param>
public sealed record AppAttributionDiagnostics(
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
    bool CatalogAvailable = false,
    IReadOnlyList<FlowOwnerSnapshot>? TopFlows = null);
