namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>故障事件（服务/UI 消费；主文档 §11.4）。</summary>
/// <param name="Id">故障 ID。</param>
/// <param name="At">发生时间。</param>
/// <param name="Severity">严重度。</param>
/// <param name="ModuleId">来源模块/组件 ID。</param>
/// <param name="Operation">发生故障的操作名。</param>
/// <param name="Error">结构化错误。</param>
/// <param name="UserVisible">是否需向用户展示。</param>
/// <param name="UserMessage">面向用户的说明（可空）。</param>
/// <param name="TraceId">链路追踪 ID。</param>
public sealed record FaultEvent(
    Guid Id,
    DateTimeOffset At,
    FaultSeverity Severity,
    string ModuleId,
    string Operation,
    ErrorInfo Error,
    bool UserVisible,
    string? UserMessage,
    Guid TraceId);
