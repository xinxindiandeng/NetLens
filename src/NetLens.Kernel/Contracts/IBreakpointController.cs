namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>断点控制契约（应用平面改包放行/中止/自动超时）。</summary>
public interface IBreakpointController
{
    /// <summary>进入断点等待：阻塞直到放行、中止或超时自动放行。</summary>
    /// <param name="request">断点请求。</param>
    /// <param name="ct">取消令牌（取消时移除等待并抛出 <see cref="OperationCanceledException"/>）。</param>
    Task<BreakpointDecision> WaitAsync(BreakpointRequest request, CancellationToken ct);

    /// <summary>放行指定暂停（可携带修改）；暂停不存在时抛出带 <c>app.rule.breakpoint_not_found</c> 的 <see cref="NetLensException"/>。</summary>
    /// <param name="pauseId">断点暂停 ID。</param>
    /// <param name="edit">放行修改（空表示原样放行）。</param>
    /// <param name="ct">取消令牌。</param>
    Task ResumeAsync(Guid pauseId, BreakpointEdit? edit, CancellationToken ct);

    /// <summary>中止指定暂停（不放行）；暂停不存在时抛出带 <c>app.rule.breakpoint_not_found</c> 的 <see cref="NetLensException"/>。</summary>
    /// <param name="pauseId">断点暂停 ID。</param>
    /// <param name="ct">取消令牌。</param>
    Task AbortAsync(Guid pauseId, CancellationToken ct);

    /// <summary>当前处于等待中的断点会话快照。</summary>
    IReadOnlyList<BreakpointSession> Active { get; }
}
