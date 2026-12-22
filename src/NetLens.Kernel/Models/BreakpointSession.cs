namespace NetLens.Kernel.Models;

/// <summary>处于等待中的断点会话快照。</summary>
/// <param name="PauseId">断点暂停 ID。</param>
/// <param name="Phase">断点阶段。</param>
/// <param name="Summary">摘要。</param>
/// <param name="PausedAt">进入等待的时间。</param>
/// <param name="AutoResumeAfter">自动放行超时。</param>
/// <param name="RuleId">命中规则 ID（可空）。</param>
public sealed record BreakpointSession(
    Guid PauseId,
    string Phase,
    string Summary,
    DateTimeOffset PausedAt,
    TimeSpan AutoResumeAfter,
    string? RuleId = null);
