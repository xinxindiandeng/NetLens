namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>原始包/重放发送器契约。</summary>
public interface IPacketSender
{
    /// <summary>执行发送计划并返回回执；预期失败通过 <see cref="Result{T}.Error"/> 返回。</summary>
    /// <param name="plan">发送计划。</param>
    /// <param name="ct">取消令牌。</param>
    Task<Result<SendResult>> SendAsync(SendPlan plan, CancellationToken ct);
}
