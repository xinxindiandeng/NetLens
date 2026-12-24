namespace NetLens.Kernel.Models;

/// <summary>重写引擎动作结果。</summary>
public enum ActionOutcome
{
    /// <summary>无规则命中或未产生变更。</summary>
    NoMatch,

    /// <summary>已应用重写动作。</summary>
    Modified,

    /// <summary>被规则阻断。</summary>
    Blocked,
}

/// <summary>应用层交换上下文（重写 / 断点 / 改包通道输入；不可变）。</summary>
/// <param name="ExchangeId">Exchange ID（可空）。</param>
/// <param name="SessionId">会话 ID（可空）。</param>
/// <param name="FlowKey">流键（可空）。</param>
/// <param name="Request">请求数据。</param>
/// <param name="Response">响应数据（可空）。</param>
public sealed record HttpExchangeContext(
    long? ExchangeId,
    long? SessionId,
    FlowKey? FlowKey,
    HttpRequestData Request,
    HttpResponseData? Response = null);

/// <summary>重写管线执行结果。</summary>
/// <param name="Outcome">动作结果。</param>
/// <param name="Summary">摘要（不含敏感载荷）。</param>
/// <param name="Mutations">修改记录列表。</param>
/// <param name="Elapsed">耗时。</param>
/// <param name="Request">改写后的请求（无变更时与原请求一致）。</param>
/// <param name="Response">改写后的响应（可空）。</param>
public sealed record RewriteOutcome(
    ActionOutcome Outcome,
    string Summary,
    IReadOnlyList<MutationRecord> Mutations,
    TimeSpan Elapsed,
    HttpRequestData? Request = null,
    HttpResponseData? Response = null)
{
    /// <summary>是否产生了修改。</summary>
    public bool IsModified => Outcome == ActionOutcome.Modified;
}
