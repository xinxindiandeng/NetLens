namespace NetLens.Kernel.Models;

/// <summary>改包平面（原始包平面 / 应用会话平面）。</summary>
public enum MutationPlane
{
    /// <summary>原始包平面：链路层/网络层字节帧。</summary>
    RawPacket,

    /// <summary>应用会话平面：代理解密后的请求/响应。</summary>
    Application,
}

/// <summary>字节级改包算子种类。</summary>
public enum MutationKind
{
    /// <summary>替换指定区间。</summary>
    Replace,

    /// <summary>在偏移处插入字节（不删除）。</summary>
    Insert,

    /// <summary>删除指定区间。</summary>
    Delete,

    /// <summary>按模式填充指定区间。</summary>
    Fill,

    /// <summary>按表达式生成字节。</summary>
    Expression,

    /// <summary>就地覆写指定字节（长度不变）。</summary>
    PatchBytes,
}

/// <summary>填充模式。</summary>
public enum FillMode
{
    /// <summary>固定字节。</summary>
    Fixed,

    /// <summary>伪随机字节。</summary>
    Random,

    /// <summary>递增序列。</summary>
    Increment,

    /// <summary>按步长递增。</summary>
    Step,

    /// <summary>变量值。</summary>
    Variable,

    /// <summary>表达式结果。</summary>
    Expression,
}

/// <summary>原始包只读视图（改包引擎输入帧）。</summary>
/// <param name="Frame">完整原始帧字节。</param>
/// <param name="FlowKey">所属流键（未知为 <c>null</c>）。</param>
/// <param name="Direction">方向。</param>
/// <param name="PacketId">包 ID（可空）。</param>
/// <param name="Timestamp">时间戳。</param>
public sealed record RawPacketView(
    ReadOnlyMemory<byte> Frame,
    FlowKey? FlowKey = null,
    PacketDirection Direction = PacketDirection.Unknown,
    long? PacketId = null,
    DateTimeOffset Timestamp = default)
{
    /// <summary>帧字节长度。</summary>
    public int Length => Frame.Length;
}

/// <summary>应用层会话只读快照（改包/回抓用）。</summary>
/// <param name="ExchangeId">应用会话 ID。</param>
/// <param name="SessionId">抓包会话 ID。</param>
/// <param name="FlowId">流 ID。</param>
/// <param name="FlowKey">流键（可空）。</param>
/// <param name="Request">请求数据。</param>
/// <param name="Response">响应数据（可空）。</param>
/// <param name="At">时间。</param>
/// <param name="Error">错误说明（可空）。</param>
public sealed record ExchangeSnapshot(
    long ExchangeId,
    long SessionId,
    long FlowId,
    FlowKey? FlowKey,
    HttpRequestData Request,
    HttpResponseData? Response,
    DateTimeOffset At,
    string? Error = null);

/// <summary>改包生命周期阶段。</summary>
public enum ModificationStage
{
    /// <summary>已分析。</summary>
    Analyzed,

    /// <summary>已规划。</summary>
    Planned,

    /// <summary>已校验/预览。</summary>
    Validated,

    /// <summary>已应用（拦截放行中）。</summary>
    Applied,

    /// <summary>已放行。</summary>
    Released,

    /// <summary>已发送。</summary>
    Sent,

    /// <summary>已回抓。</summary>
    Recaptured,

    /// <summary>已关联。</summary>
    Correlated,

    /// <summary>已验证。</summary>
    Verified,

    /// <summary>失败。</summary>
    Failed,

    /// <summary>已中止。</summary>
    Aborted,

    /// <summary>已过期（未回抓）。</summary>
    Expired,
}

/// <summary>改包执行通道（决定走哪个模块组件）。</summary>
public enum ModificationChannel
{
    /// <summary>应用平面断点放行改包。</summary>
    BreakpointResume,

    /// <summary>应用平面重写规则。</summary>
    ProxyRewrite,

    /// <summary>原始包拦截修改放行。</summary>
    RawInterceptModify,

    /// <summary>发送器注入。</summary>
    SenderInject,

    /// <summary>重放重发。</summary>
    ReplayResend,
}

/// <summary>语义级改包目标（由解析树字段定位，避免手算偏移）。</summary>
/// <param name="FilterName">显示过滤器字段名。</param>
/// <param name="Occurrence">第 N 次出现（0 起始）。</param>
/// <param name="RelativeOffset">字段内相对偏移（可空）。</param>
/// <param name="Length">目标长度（可空）。</param>
/// <param name="Mode">模式：Replace/Insert/Delete/Fill/Expression。</param>
/// <param name="Data">替换/插入数据。</param>
/// <param name="Expression">表达式。</param>
/// <param name="VariableName">变量名。</param>
/// <param name="DeleteLength">删除长度。</param>
/// <param name="Fill">填充模式。</param>
public sealed record FieldTarget(
    string FilterName,
    int Occurrence = 0,
    int? RelativeOffset = null,
    int? Length = null,
    string Mode = "Replace",
    byte[]? Data = null,
    string? Expression = null,
    string? VariableName = null,
    int? DeleteLength = null,
    FillMode? Fill = null);

/// <summary>字节级改包算子（原子、可序列化）。</summary>
/// <param name="Kind">算子种类。</param>
/// <param name="Offset">帧内绝对偏移。</param>
/// <param name="DeleteLength">删除长度（Replace/Delete 用）。</param>
/// <param name="Data">写入数据。</param>
/// <param name="Length">填充/覆盖长度。</param>
/// <param name="Fill">填充模式。</param>
/// <param name="Expression">表达式。</param>
/// <param name="VariableName">变量名。</param>
/// <param name="Seed">随机种子。</param>
/// <param name="Step">步长。</param>
public sealed record MutationOp(
    MutationKind Kind,
    int Offset,
    int? DeleteLength = null,
    byte[]? Data = null,
    int Length = 0,
    FillMode? Fill = null,
    string? Expression = null,
    string? VariableName = null,
    long Seed = 0,
    long Step = 0);

/// <summary>协议一致性修复开关。</summary>
/// <param name="RecalcNetworkLengths">重算网络层长度。</param>
/// <param name="RecalcChecksums">重算校验和。</param>
/// <param name="FixTcpSequence">修复 TCP 序号补偿。</param>
/// <param name="FixHttpFraming">修复 HTTP 分帧（Content-Length/chunked）。</param>
/// <param name="AllowTlsRecordResize">允许 TLS 记录变长（仅应用平面）。</param>
/// <param name="KeepSize">保持报文总长度不变。</param>
/// <param name="DryRun">仅干跑不落字节。</param>
/// <param name="MaxLengthDelta">允许最大长度变化。</param>
public sealed record RepairOptions(
    bool RecalcNetworkLengths = true,
    bool RecalcChecksums = true,
    bool FixTcpSequence = true,
    bool FixHttpFraming = true,
    bool AllowTlsRecordResize = false,
    bool KeepSize = false,
    bool DryRun = true,
    int MaxLengthDelta = 65535);

/// <summary>规划请求（UI 草案 / AI 建议 / 规则动作统一入口）。</summary>
/// <param name="SessionId">会话 ID（可空）。</param>
/// <param name="SourcePacketId">源包 ID（可空）。</param>
/// <param name="SourceExchangeId">源 Exchange ID（可空）。</param>
/// <param name="Plane">改包平面。</param>
/// <param name="Channel">执行通道。</param>
/// <param name="FieldTargets">语义级目标。</param>
/// <param name="Ops">字节级算子。</param>
/// <param name="Repair">修复开关。</param>
/// <param name="RuleId">规则 ID（可空）。</param>
/// <param name="SuggestedByInsightId">建议洞察 ID（可空）。</param>
/// <param name="Notes">备注（可空）。</param>
/// <param name="ArmRecapture">执行后是否登记回抓期望。</param>
/// <param name="AppEdit">应用平面语义编辑（<see cref="ModificationChannel.BreakpointResume"/> 等；空字段表示保持原值；可空）。</param>
public sealed record ModificationPlanRequest(
    long? SessionId,
    long? SourcePacketId,
    long? SourceExchangeId,
    MutationPlane Plane,
    ModificationChannel Channel,
    IReadOnlyList<FieldTarget>? FieldTargets = null,
    IReadOnlyList<MutationOp>? Ops = null,
    RepairOptions? Repair = null,
    string? RuleId = null,
    string? SuggestedByInsightId = null,
    string? Notes = null,
    bool ArmRecapture = true,
    BreakpointEdit? AppEdit = null);

/// <summary>不可变改包计划。</summary>
/// <param name="Id">计划 ID。</param>
/// <param name="LineageId">轨迹 ID（规划服务落库后填充）。</param>
/// <param name="SessionId">会话 ID。</param>
/// <param name="SourcePacketId">源包 ID。</param>
/// <param name="SourceExchangeId">源 Exchange ID。</param>
/// <param name="Plane">改包平面。</param>
/// <param name="Channel">执行通道。</param>
/// <param name="ResolvedOps">解析后的字节级算子。</param>
/// <param name="Repair">修复开关。</param>
/// <param name="TargetPacketIds">目标包 ID 列表。</param>
/// <param name="RuleId">规则 ID。</param>
/// <param name="SuggestedByInsightId">建议洞察 ID。</param>
/// <param name="CreatedAt">创建时间。</param>
/// <param name="Notes">备注。</param>
/// <param name="AppEdit">应用平面语义编辑（可空；空字段表示保持原值）。</param>
public sealed record ModificationPlan(
    Guid Id,
    Guid? LineageId,
    long? SessionId,
    long? SourcePacketId,
    long? SourceExchangeId,
    MutationPlane Plane,
    ModificationChannel Channel,
    IReadOnlyList<MutationOp> ResolvedOps,
    RepairOptions Repair,
    IReadOnlyList<long>? TargetPacketIds,
    string? RuleId,
    string? SuggestedByInsightId,
    DateTimeOffset CreatedAt,
    string? Notes,
    BreakpointEdit? AppEdit = null);

/// <summary>预览中的字段变化。</summary>
/// <param name="FilterName">字段过滤器名。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Before">修改前文本/十六进制摘要。</param>
/// <param name="After">修改后文本/十六进制摘要。</param>
/// <param name="Offset">偏移。</param>
/// <param name="Length">长度。</param>
/// <param name="IsGenerated">是否由修复器/引擎自动生成。</param>
public sealed record FieldChange(
    string FilterName,
    string DisplayName,
    string Before,
    string After,
    int Offset,
    int Length,
    bool IsGenerated = false);

/// <summary>校验问题级别。</summary>
public enum ModificationIssueSeverity
{
    /// <summary>提示。</summary>
    Info,

    /// <summary>警告。</summary>
    Warning,

    /// <summary>错误（校验不通过）。</summary>
    Error,

    /// <summary>阻塞（禁止执行）。</summary>
    Blocker,
}

/// <summary>校验/修复问题。</summary>
/// <param name="Severity">级别。</param>
/// <param name="Code">问题码（如 <c>MOD.OFFSET_OUT_OF_RANGE</c>）。</param>
/// <param name="Message">说明。</param>
/// <param name="Offset">偏移（可空）。</param>
/// <param name="Length">长度（可空）。</param>
/// <param name="Hint">修复建议（可空）。</param>
/// <param name="RepairerId">修复器 ID（可空）。</param>
public sealed record ModificationIssue(
    ModificationIssueSeverity Severity,
    string Code,
    string Message,
    int? Offset = null,
    int? Length = null,
    string? Hint = null,
    string? RepairerId = null);

/// <summary>干跑预览结果。</summary>
/// <param name="OriginalLength">原始长度。</param>
/// <param name="ModifiedLength">修改后长度。</param>
/// <param name="LengthDelta">长度变化。</param>
/// <param name="FieldChanges">字段变化列表。</param>
/// <param name="ModifiedPayload">修改后载荷。</param>
/// <param name="FramedBytes">修改后帧字节。</param>
/// <param name="Fingerprint">修改后指纹。</param>
/// <param name="Issues">问题列表。</param>
/// <param name="AppliedRepairers">已应用修复器。</param>
/// <param name="DiffSummary">差异摘要。</param>
public sealed record ModificationPreview(
    int OriginalLength,
    int ModifiedLength,
    int LengthDelta,
    IReadOnlyList<FieldChange> FieldChanges,
    ReadOnlyMemory<byte>? ModifiedPayload,
    ReadOnlyMemory<byte>? FramedBytes,
    Primitives.PayloadFingerprint Fingerprint,
    IReadOnlyList<ModificationIssue> Issues,
    IReadOnlyList<string> AppliedRepairers,
    string? DiffSummary = null);

/// <summary>校验结果。</summary>
/// <param name="IsValid">无 Error/Blocker 时为 <c>true</c>。</param>
/// <param name="Issues">问题列表。</param>
/// <param name="Preview">预览（校验通过时产出）。</param>
/// <param name="FailureCode">失败码（可空）。</param>
public sealed record ModificationValidation(
    bool IsValid,
    IReadOnlyList<ModificationIssue> Issues,
    ModificationPreview? Preview,
    string? FailureCode);

/// <summary>改包执行上下文。</summary>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="SessionId">会话 ID。</param>
/// <param name="InterceptId">原始包拦截 ID（可空）。</param>
/// <param name="BreakpointPauseId">断点暂停 ID（可空）。</param>
/// <param name="SourcePacket">源包视图（可空）。</param>
/// <param name="SourceExchange">源会话快照（可空）。</param>
/// <param name="Services">宿主服务定位器（可空）。</param>
/// <param name="Scope">日志作用域（可空）。</param>
/// <param name="TargetEndpoint">发送目标端点（可空，SenderInject 用）。</param>
/// <param name="ReplayOptions">重放选项（可空，ReplayResend 用）。</param>
public sealed record ModificationApplyContext(
    Guid LineageId,
    long SessionId,
    Guid? InterceptId,
    Guid? BreakpointPauseId,
    RawPacketView? SourcePacket,
    ExchangeSnapshot? SourceExchange,
    IServiceProvider? Services,
    object? Scope = null,
    Primitives.Endpoint? TargetEndpoint = null,
    ReplayOptions? ReplayOptions = null);

/// <summary>改包执行选项。</summary>
/// <param name="DryRun">仅校验/预览，不提交通道。</param>
/// <param name="ArmRecapture">成功后是否登记回抓期望。</param>
/// <param name="RecaptureWindow">回抓窗口（3–120 秒；默认 30 秒）。</param>
/// <param name="InterceptId">原始包拦截 ID（RawInterceptModify 用）。</param>
/// <param name="BreakpointPauseId">断点暂停 ID（BreakpointResume 用）。</param>
/// <param name="TargetEndpoint">发送目标端点（SenderInject 用）。</param>
/// <param name="SourceExchange">源会话快照（ProxyRewrite / ReplayResend 用；可空）。</param>
/// <param name="Replay">重放选项（ReplayResend 用；可空，默认单次发送）。</param>
public sealed record ModificationExecutionOptions(
    bool DryRun = false,
    bool ArmRecapture = true,
    TimeSpan? RecaptureWindow = null,
    Guid? InterceptId = null,
    Guid? BreakpointPauseId = null,
    Primitives.Endpoint? TargetEndpoint = null,
    ExchangeSnapshot? SourceExchange = null,
    ReplayOptions? Replay = null);

/// <summary>改包执行回执。</summary>
/// <param name="IsSuccess">是否成功。</param>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="PlanId">计划 ID。</param>
/// <param name="Channel">执行通道。</param>
/// <param name="Stage">结束阶段。</param>
/// <param name="EmittedFrame">实际提交/发送的帧字节（可空）。</param>
/// <param name="InterceptId">拦截 ID（可空）。</param>
/// <param name="BreakpointPauseId">断点暂停 ID（可空）。</param>
/// <param name="Send">发送回执（可空）。</param>
/// <param name="Error">失败错误（成功为 <c>null</c>）。</param>
/// <param name="At">完成时间。</param>
/// <param name="RewrittenRequest">重写后的请求（仅 <see cref="ModificationChannel.ProxyRewrite"/> 成功时非空）。</param>
/// <param name="RewrittenResponse">重写后的响应（仅 <see cref="ModificationChannel.ProxyRewrite"/> 且存在响应时非空）。</param>
/// <param name="Replay">重放汇总（仅 <see cref="ModificationChannel.ReplayResend"/> 成功时非空）。</param>
public sealed record ModificationExecutionResult(
    bool IsSuccess,
    Guid LineageId,
    Guid PlanId,
    ModificationChannel Channel,
    ModificationStage Stage,
    ReadOnlyMemory<byte>? EmittedFrame,
    Guid? InterceptId,
    Guid? BreakpointPauseId,
    SendResult? Send,
    Primitives.ErrorInfo? Error,
    DateTimeOffset At,
    HttpRequestData? RewrittenRequest = null,
    HttpResponseData? RewrittenResponse = null,
    ReplaySummary? Replay = null);
