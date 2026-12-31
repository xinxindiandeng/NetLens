namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>转发侧规则闸契约（实现位于 <c>Modules.Rules</c>）：按规则快照给出重定向目标与断点暂停请求。</summary>
public interface IProxyRuleGate
{
    /// <summary>是否还有启用的断点规则（无则 HTTPS 解密路径不预读请求头，保持零开销）。</summary>
    bool HasBreakpointRules { get; }

    /// <summary>评估一个请求；无命中返回 <see cref="ProxyInterception.None"/>（调用方按原目标连接、原样转发）。</summary>
    /// <param name="context">交换上下文（只读请求）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<ProxyInterception> EvaluateAsync(HttpExchangeContext context, CancellationToken ct);
}
