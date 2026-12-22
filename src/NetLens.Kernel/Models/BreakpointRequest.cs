namespace NetLens.Kernel.Models;

/// <summary>断点等待请求（由代理/规则管线在命中断点规则时提交）。</summary>
/// <param name="Phase">断点阶段（如 <c>Request</c> / <c>Response</c> / <c>Packet</c>）。</param>
/// <param name="Summary">展示给用户的一句话摘要（不含敏感载荷）。</param>
/// <param name="AutoResumeAfter">自动放行超时（空则用控制器默认值）。</param>
/// <param name="RuleId">命中规则 ID（可空）。</param>
public sealed record BreakpointRequest(
    string Phase,
    string Summary,
    TimeSpan? AutoResumeAfter = null,
    string? RuleId = null);
