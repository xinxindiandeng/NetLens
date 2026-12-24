namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>重放引擎契约（实现位于 <c>NetLens.Services</c> 的 <c>ReplayService</c>）：以改后请求重放/新建连接发送。</summary>
public interface IReplayEngine
{
    /// <summary>以给定请求重放到原目标（或指定端点）并返回发送回执与汇总。</summary>
    /// <param name="request">重放请求。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<ReplayResendResult> ResendRequestAsync(ReplayResendRequest request, CancellationToken ct);
}
