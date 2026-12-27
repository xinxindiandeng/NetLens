namespace NetLens.Kernel.Events;

using NetLens.Kernel.Models;

/// <summary>
/// 备注变更事件（添加 / 删除后由用例经 <see cref="NetLens.Kernel.Contracts.IAppEventBus"/> 发出）：
/// 界面按「包 + 来源」增量刷新，不必重载整页（UI 规范 §24.2 / 主文档 §6.2）。
/// </summary>
/// <param name="SessionId">所属会话 Id（<c>0</c> 表示未关联会话，按包 ID 定位）。</param>
/// <param name="NoteId">备注 Id。</param>
/// <param name="PacketId">包 Id（删除时取备注锚点的包 Id）。</param>
/// <param name="Deleted"><c>true</c> 表示删除，<c>false</c> 表示新增。</param>
/// <param name="Source">字节来源（备注按 <c>PacketId + Source</c> 分组，用于字节视图过滤）。</param>
public sealed record NoteChanged(
    long SessionId,
    long NoteId,
    long? PacketId,
    bool Deleted,
    ByteViewSource Source = ByteViewSource.RawFrame);

/// <summary>新包追加事件（会话实时抓包 / 导入时由应用层发出，界面可增量拉取）。</summary>
/// <param name="SessionId">会话 Id。</param>
/// <param name="Count">本次追加包数。</param>
public sealed record PacketsAppended(long SessionId, int Count);

/// <summary>抓包状态变化事件（启动 / 停止 / 失败）。</summary>
/// <param name="SessionId">会话 Id（未创建会话时为 <c>0</c>）。</param>
/// <param name="Capturing">当前是否在抓包。</param>
/// <param name="Message">状态说明（可空）。</param>
public sealed record CaptureStateChanged(long SessionId, bool Capturing, string? Message = null);

/// <summary>
/// 应用抓包范围变更事件（v3.54）：抓包启动时由抓包服务发布初始范围，会话中目标热更新成功后由应用抓包服务发布新范围。
/// 目标条据此即时刷新 chips，不重启抓包、不改变已有包与序号。
/// </summary>
/// <param name="SessionId">所属会话 Id。</param>
/// <param name="Scope">新的不可变应用抓包范围（目标 / 排除项 / 包含子进程）。</param>
/// <param name="UpdatedAtUtc">生效时间（UTC）。</param>
public sealed record CaptureScopeChanged(
    long SessionId,
    AppCaptureScope Scope,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// 流式分析洞察事件（v3.81 / F109）：由 <c>AnalyzeTrafficUseCase</c> 在为每条洞察投影 DTO 的同时发布，
/// 洞察面板据此逐条追加卡片，不必等整份报告。
/// </summary>
/// <param name="Index">本次流内的洞察序号（从 1 起，按产出顺序）。</param>
/// <param name="Insight">洞察（含证据 / 引擎 / 置信度）。</param>
public sealed record AnalysisInsightStreamed(int Index, AnalysisInsight Insight);

/// <summary>包分析完成事件（v3.72）：由 <c>PacketAnalysisService</c> 在报告生成后发布，洞察面板据此刷新。</summary>
/// <param name="ReportId">报告 Id。</param>
/// <param name="SessionId">会话 Id（可空）。</param>
/// <param name="Kind">分析类型。</param>
/// <param name="InsightCount">洞察条数。</param>
/// <param name="UsedLlm">是否使用了 LLM。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
/// <param name="At">完成时间。</param>
public sealed record AnalysisCompleted(
    long ReportId,
    long? SessionId,
    AnalysisKind Kind,
    int InsightCount,
    bool UsedLlm,
    long ElapsedMs,
    DateTimeOffset At);
