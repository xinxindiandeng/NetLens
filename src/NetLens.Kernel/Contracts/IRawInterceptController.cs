namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>原始包拦截队列控制契约（供改包服务调用；驱动后端未实现时可 <see cref="IsSupported"/> 为 false）。</summary>
public interface IRawInterceptController
{
    /// <summary>当前宿主是否具备原始包拦截后端。</summary>
    bool IsSupported { get; }

    /// <summary>当前等待判决的拦截列表。</summary>
    IReadOnlyList<PendingIntercept> Pending { get; }

    /// <summary>提交拦截判决（放行/修改/丢弃）。</summary>
    /// <param name="interceptId">拦截 ID。</param>
    /// <param name="decision">判决。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask SubmitDecisionAsync(Guid interceptId, RawInterceptDecision decision, CancellationToken ct = default);

    /// <summary>中止全部等待中的拦截（按原策略放行/清理）。</summary>
    /// <param name="reason">原因。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask AbortAllAsync(string reason, CancellationToken ct = default);

    /// <summary>等待队列变化通知。</summary>
    event Action? PendingChanged;
}
