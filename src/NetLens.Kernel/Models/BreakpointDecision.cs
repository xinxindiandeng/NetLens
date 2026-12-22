namespace NetLens.Kernel.Models;

/// <summary>断点决策结果。</summary>
/// <param name="PauseId">断点暂停 ID。</param>
/// <param name="Verdict">结束方式。</param>
/// <param name="Edit">放行时携带的修改（无修改为 <c>null</c>）。</param>
/// <param name="At">结束时间。</param>
public sealed record BreakpointDecision(
    Guid PauseId,
    BreakpointVerdict Verdict,
    BreakpointEdit? Edit,
    DateTimeOffset At)
{
    /// <summary>是否因等待超时自动放行。</summary>
    public bool TimedOut => Verdict == BreakpointVerdict.Timeout;
}
