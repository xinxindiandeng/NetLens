namespace NetLens.Kernel.Models;

/// <summary>原始包拦截判决种类。</summary>
public enum RawInterceptVerdict
{
    /// <summary>原样放行。</summary>
    Allow,

    /// <summary>修改后放行。</summary>
    Modify,

    /// <summary>丢弃。</summary>
    Drop,
}

/// <summary>原始包拦截判决。</summary>
/// <param name="Verdict">判决种类。</param>
/// <param name="ModifiedFrame">修改后的完整帧（仅 <see cref="RawInterceptVerdict.Modify"/> 使用）。</param>
/// <param name="Reason">说明（可空）。</param>
public sealed record RawInterceptDecision(
    RawInterceptVerdict Verdict,
    byte[]? ModifiedFrame = null,
    string? Reason = null);

/// <summary>等待判决的拦截项快照。</summary>
/// <param name="Id">拦截 ID。</param>
/// <param name="PacketId">包 ID（可空）。</param>
/// <param name="FlowKey">流键（可空）。</param>
/// <param name="Direction">方向。</param>
/// <param name="Length">帧长度。</param>
/// <param name="Since">进入等待的时间。</param>
/// <param name="RuleId">命中规则 ID（可空）。</param>
public sealed record PendingIntercept(
    Guid Id,
    long? PacketId,
    FlowKey? FlowKey,
    PacketDirection Direction,
    int Length,
    DateTimeOffset Since,
    string? RuleId = null);
