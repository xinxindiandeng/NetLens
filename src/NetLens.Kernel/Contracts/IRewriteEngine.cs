namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>应用层重写引擎契约（实现位于 <c>Modules.Rules</c>）：按规则存储快照重写请求/响应，或执行单条一次性规则。</summary>
public interface IRewriteEngine
{
    /// <summary>对请求应用所有命中的应用平面请求阶段规则。</summary>
    /// <param name="context">交换上下文。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<RewriteOutcome> ApplyRequestAsync(HttpExchangeContext context, CancellationToken ct);

    /// <summary>对响应应用所有命中的应用平面响应阶段规则。</summary>
    /// <param name="context">交换上下文。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<RewriteOutcome> ApplyResponseAsync(HttpExchangeContext context, CancellationToken ct);

    /// <summary>只执行单条规则（一次性规则，不写入规则存储；<see cref="ModificationChannel.ProxyRewrite"/> 通道使用）。</summary>
    /// <param name="context">交换上下文。</param>
    /// <param name="rule">规则定义。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<RewriteOutcome> ApplyRuleAsync(HttpExchangeContext context, RuleDefinition rule, CancellationToken ct);
}
