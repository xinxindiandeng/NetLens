namespace NetLens.Kernel.Models;

/// <summary>应用候选查询条件（应用选择器数据源；不读取窗口标题/命令行等平台扩展字段）。</summary>
/// <param name="Search">搜索关键字：匹配 AppId、规范化应用名、路径或实例名（忽略大小写，空表示不过滤）。</param>
/// <param name="IncludeSystem">
/// 是否包含系统目录进程（Windows 目录下或路径不可读的受保护进程）；默认 <c>false</c> 过滤掉系统应用。
/// </param>
/// <param name="OnlyWithWindow">是否仅保留至少一个实例有可见顶层窗口的应用（近似前台过滤；不读取窗口标题与焦点）。</param>
public sealed record AppCatalogQuery(
    string? Search = null,
    bool IncludeSystem = false,
    bool OnlyWithWindow = false);

/// <summary>按 AppIdentity 聚合后的可抓取应用（多开实例合并）。</summary>
/// <param name="AppId">应用身份（由 <see cref="AppIdentityFactory"/> 唯一生成）。</param>
/// <param name="Name">规范化应用名（去 <c>.exe</c> 后缀、小写）。</param>
/// <param name="Path">首个可读实例的原始完整路径（全部实例均无路径时为 <c>null</c>）。</param>
/// <param name="Instances">运行中实例快照（按 PID 升序）。</param>
/// <param name="Publisher">发布者（取首个可读实例的文件版本公司名；读不到时为 <c>null</c>）。</param>
/// <param name="HasWindow">是否至少一个实例有可见顶层窗口（多开合并）。</param>
/// <param name="IsElevated">是否至少一个实例以提升态运行（管理员）。</param>
public sealed record AppCandidate(
    string AppId,
    string Name,
    string? Path,
    IReadOnlyList<RunningProcessInfo> Instances,
    string? Publisher = null,
    bool HasWindow = false,
    bool IsElevated = false)
{
    /// <summary>运行中实例数（多开合并展示）。</summary>
    public int InstanceCount => Instances?.Count ?? 0;
}

/// <summary>应用候选列表结果：区分「可用但为空」与「平台目录不可用」。</summary>
/// <param name="Applications">按名称（忽略大小写）、路径、AppId 排序的应用候选。</param>
/// <param name="Available">平台进程枚举能力是否可用。</param>
/// <param name="UnavailableReason">不可用原因（可用时为 <c>null</c>）。</param>
public sealed record AppCandidateListing(
    IReadOnlyList<AppCandidate> Applications,
    bool Available,
    string? UnavailableReason);

/// <summary>
/// 应用抓包选择（结构化）：选择器与 AppId 可混合提供，排除项同样支持选择器或 AppId；
/// 解析结果为一个不可变 <see cref="AppCaptureScope"/>（排除优先）。
/// </summary>
/// <param name="Selectors">包含目标选择器（序号 / <c>#序号</c> / <c>pid:&lt;PID&gt;</c> / 名称 / 路径）。</param>
/// <param name="AppIds">包含目标 AppId（来自 <see cref="AppCandidate.AppId"/>；按应用身份覆盖全部实例与未来新实例）。</param>
/// <param name="ExcludeSelectors">排除目标选择器（与包含选择器语法一致）。</param>
/// <param name="ExcludeAppIds">排除目标 AppId（按应用身份排除全部实例与未来新实例）。</param>
/// <param name="IncludeChildren">是否包含目标进程的子进程树（深度 ≤8）。</param>
public sealed record AppCaptureSelection(
    IReadOnlyList<string>? Selectors = null,
    IReadOnlyList<string>? AppIds = null,
    IReadOnlyList<string>? ExcludeSelectors = null,
    IReadOnlyList<string>? ExcludeAppIds = null,
    bool IncludeChildren = false);

/// <summary>单个应用下的进程实例归属汇总（仅在汇总请求包含实例明细时填充）。</summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="PacketCount">归属到该实例的包数。</param>
/// <param name="ByteCount">归属到该实例的捕获字节数。</param>
public sealed record AppCaptureInstanceSummary(
    int Pid,
    long PacketCount,
    long ByteCount);

/// <summary>单个应用维度的抓包归属汇总（来自已持久化的包归属字段）。</summary>
/// <param name="AppId">应用身份。</param>
/// <param name="Name">进程可执行文件名（如 <c>chrome.exe</c>）。</param>
/// <param name="Path">完整路径（不可得时为 <c>null</c>）。</param>
/// <param name="Pids">出现过的进程 PID（升序去重）。</param>
/// <param name="PacketCount">归属到该应用的包数。</param>
/// <param name="ByteCount">归属到该应用的捕获字节数（按 <see cref="PacketRecord.CapturedLength"/> 累加）。</param>
/// <param name="FlowCount">归属到该应用的流数（按 <see cref="PacketRecord.FlowId"/> 去重；无流 ID 的包不计）。</param>
/// <param name="HighConfidencePackets">高置信归属包数（<see cref="AttributionConfidence.Exact"/> / <see cref="AttributionConfidence.High"/>）。</param>
/// <param name="InferredConfidencePackets">推断归属包数（<see cref="AttributionConfidence.Inferred"/>，如 ETW 时间窗兜底）。</param>
/// <param name="Instances">实例明细（未请求时为空数组）。</param>
public sealed record AppCaptureAppSummary(
    string AppId,
    string Name,
    string? Path,
    IReadOnlyList<int> Pids,
    long PacketCount,
    long ByteCount,
    int FlowCount,
    long HighConfidencePackets,
    long InferredConfidencePackets,
    IReadOnlyList<AppCaptureInstanceSummary> Instances);

/// <summary>会话级归属统计：已归属 / 未归属包数与置信度分布。</summary>
/// <param name="PacketCount">会话包总数。</param>
/// <param name="AttributedPackets">带进程归属的包数。</param>
/// <param name="UnattributedPackets">无进程归属的包数（未启用按应用抓包或旧版本未记录归属）。</param>
/// <param name="HighConfidencePackets">高置信归属包数（Exact / High）。</param>
/// <param name="InferredConfidencePackets">推断归属包数（Inferred）。</param>
public sealed record AttributionStats(
    long PacketCount,
    long AttributedPackets,
    long UnattributedPackets,
    long HighConfidencePackets,
    long InferredConfidencePackets)
{
    /// <summary>未归属率（0–1；无包时为 0）。</summary>
    public double UnattributedRatio => PacketCount == 0 ? 0d : (double)UnattributedPackets / PacketCount;
}

/// <summary>会话应用抓包汇总（应用维度包/字节/流/置信度 + 总体归属统计 + 提示）。</summary>
/// <param name="SessionId">会话 ID。</param>
/// <param name="Apps">按包数降序、应用名升序的应用汇总。</param>
/// <param name="Stats">总体归属统计。</param>
/// <param name="Warnings">面向用户的只读提示（如会话内没有归属数据）。</param>
public sealed record AppCaptureSummary(
    long SessionId,
    IReadOnlyList<AppCaptureAppSummary> Apps,
    AttributionStats Stats,
    IReadOnlyList<string> Warnings);

/// <summary>会话中应用抓包范围热更新的结果（会话 ID + 生效的新范围 + 更新时间）。</summary>
/// <param name="SessionId">会话 ID。</param>
/// <param name="Scope">已生效的不可变应用抓包范围。</param>
/// <param name="UpdatedAtUtc">更新生效时间（UTC）。</param>
public sealed record AppCaptureScopeUpdate(
    long SessionId,
    AppCaptureScope Scope,
    DateTimeOffset UpdatedAtUtc);
