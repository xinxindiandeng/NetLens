namespace NetLens.Kernel.Models;

/// <summary>
/// 流归属只读快照（诊断/UI）：当前应用过滤器的连接归属历史缓存条目（有向四元组 → 进程 / 来源 / 置信度）。
/// 只描述“哪条流归属到哪个进程”，不包含包载荷；由 <c>AppCaptureService</c> 诊断为 <c>FlowOwnerRowDto</c> 供桌面展示。
/// </summary>
/// <param name="Key">有向流键（本地端 → 远端；TCP/UDP + 地址 + 端口）。</param>
/// <param name="ProcessId">归属进程 PID。</param>
/// <param name="InstanceKey">进程实例标识（当前实现为 <c>pid:&lt;PID&gt;</c>）。</param>
/// <param name="Source">归属来源（系统连接表 High 或 ETW 时间窗兜底 Inferred）。</param>
/// <param name="Confidence">归属置信度：连接表命中为 High，ETW 推断为 Inferred。</param>
/// <param name="UpdatedAt">该归属最近一次命中/写入时间（UTC）。</param>
public sealed record FlowOwnerSnapshot(
    FlowKey Key,
    int ProcessId,
    string InstanceKey,
    AppAttributionSource Source,
    AttributionConfidence Confidence,
    DateTimeOffset UpdatedAt);
