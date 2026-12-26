namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>
/// 规则直接回包（F251 拦截 / F256 回复器的最小落地）：按规则判定是否直接回给客户端而不转发上游。
/// 命中返回合成响应（含正文），未命中返回 <c>null</c>；实现必须无副作用、不执行包内代码。
/// </summary>
public interface IRequestBlocker
{
    /// <summary>评估请求；命中返回要直接回给客户端的响应。</summary>
    /// <param name="context">请求上下文（响应为 <c>null</c>）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<HttpResponseData?> EvaluateAsync(HttpExchangeContext context, CancellationToken ct);
}
