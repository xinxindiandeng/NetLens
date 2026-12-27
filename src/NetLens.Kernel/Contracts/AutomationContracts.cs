namespace NetLens.Kernel.Contracts;

/// <summary>自动化接管域（M21）：内置规则（默认）与 WebHook / 转发器，同一时刻只有一个所有者。</summary>
public enum AutomationDomain
{
    /// <summary>内置规则（默认所有者）。</summary>
    BuiltInRules,

    /// <summary>WebHook 回调接管。</summary>
    WebHook,

    /// <summary>转发器接管。</summary>
    Forwarder,
}

/// <summary>自动化规则（WebHook / 转发器共用）：名称 + 匹配条件（与 Filtering 同源语法，当前仅保存展示）+ 启用 + 序号。</summary>
/// <param name="Id">规则 Id。</param>
/// <param name="Name">规则名。</param>
/// <param name="Match">匹配条件（文本）。</param>
/// <param name="Enabled">是否启用。</param>
/// <param name="Order">排序序号（升序）。</param>
public sealed record AutomationRule(Guid Id, string Name, string Match, bool Enabled, int Order);

/// <summary>自动化分发结果（测试回调 / 单次通知）。</summary>
/// <param name="Ok">是否成功（2xx）。</param>
/// <param name="StatusCode">HTTP 状态码（网络失败为 0）。</param>
/// <param name="Message">中文结果说明。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
public sealed record AutomationDispatchResult(bool Ok, int StatusCode, string Message, long ElapsedMs);

/// <summary>WebHook 运行计数快照。</summary>
/// <param name="Success">成功回调数。</param>
/// <param name="Failure">失败回调数（非 2xx / 超时 / 网络错误）。</param>
/// <param name="Dropped">丢弃回调数（非法载荷 / 每秒配额 / 并发上限）。</param>
public sealed record WebHookStats(int Success, int Failure, int Dropped);

/// <summary>转发器运行计数快照。</summary>
/// <param name="Queued">当前队列长度。</param>
/// <param name="Sent">已成功转发条数。</param>
/// <param name="Failed">失败条数。</param>
/// <param name="Dropped">队满 / 熔断 / 未启动丢弃条数。</param>
/// <param name="CircuitOpen">是否处于熔断期。</param>
public sealed record ForwarderStats(int Queued, int Sent, int Failed, int Dropped, bool CircuitOpen);

/// <summary>自动化互斥门（M21）：WebHook / 转发器接管前必须取得所有权，切换需释放旧所有者。</summary>
public interface IAutomationGate
{
    /// <summary>当前接管域。</summary>
    AutomationDomain Owner { get; }

    /// <summary>尝试取得接管权；当前由其他自动化域占用时返回 <c>false</c> 并给出中文原因。</summary>
    /// <param name="domain">目标接管域。</param>
    /// <param name="error">失败原因（成功为 <c>null</c>）。</param>
    bool Acquire(AutomationDomain domain, out string? error);

    /// <summary>释放接管权（回到内置规则）；非当前所有者返回 <c>false</c>。</summary>
    /// <param name="domain">要释放的接管域。</param>
    bool Release(AutomationDomain domain);
}

/// <summary>WebHook 分发器（M21）：出站回调、2 秒超时、每秒配额、失败按策略放行。</summary>
public interface IWebHookDispatcher
{
    /// <summary>是否运行中。</summary>
    bool IsRunning { get; }

    /// <summary>当前回调目标地址（未启动为空串）。</summary>
    string TargetUrl { get; }

    /// <summary>运行计数快照（成功 / 失败 / 丢弃）。</summary>
    WebHookStats Stats { get; }

    /// <summary>启动并取得 WebHook 接管权。</summary>
    /// <param name="targetUrl">回调目标（http / https 绝对 URL）。</param>
    /// <param name="ct">取消令牌。</param>
    Task StartAsync(string targetUrl, CancellationToken ct = default);

    /// <summary>停止并释放接管权（幂等）。</summary>
    /// <param name="ct">取消令牌。</param>
    Task StopAsync(CancellationToken ct = default);

    /// <summary>发送固定样例回调（测试连接，不影响运行态）。</summary>
    /// <param name="targetUrl">目标地址。</param>
    /// <param name="ct">取消令牌。</param>
    Task<AutomationDispatchResult> TestAsync(string targetUrl, CancellationToken ct = default);

    /// <summary>按当前运行态发送一条回调；未启动 / 配额超限 / 目标失败均不抛异常。</summary>
    /// <param name="payloadJson">回调 JSON 载荷。</param>
    /// <param name="ct">取消令牌。</param>
    Task<AutomationDispatchResult> NotifyAsync(string payloadJson, CancellationToken ct = default);

    /// <summary>
    /// 外部决策（F74）：把 <paramref name="payloadJson"/> 发给回调目标，读回 <c>{"decision":"allow|deny"}</c>。
    /// 未启动 / 载荷非法 / 超时 / 目标失败 / 决策无法识别时返回 <see cref="AutomationDecisionKind.Fallback"/>，
    /// 由调用方回落到内置规则（事件码 RUL-2006），不抛异常。
    /// </summary>
    /// <param name="payloadJson">决策请求 JSON 载荷。</param>
    /// <param name="ct">取消令牌。</param>
    Task<AutomationDecision> DecideAsync(string payloadJson, CancellationToken ct = default);
}

/// <summary>外部决策结论（F74）：<see cref="Allow"/> / <see cref="Deny"/> 由外部给出，<see cref="Fallback"/> 表示回落内置规则。</summary>
public enum AutomationDecisionKind
{
    /// <summary>外部允许。</summary>
    Allow,

    /// <summary>外部拒绝。</summary>
    Deny,

    /// <summary>回落到内置规则。</summary>
    Fallback,
}

/// <summary>外部决策结果。</summary>
/// <param name="Kind">决策类型。</param>
/// <param name="Reason">原因（<see cref="AutomationDecisionKind.Fallback"/> 时必填）。</param>
/// <param name="StatusCode">HTTP 状态码（未发出请求时为 0）。</param>
public sealed record AutomationDecision(AutomationDecisionKind Kind, string Reason, int StatusCode = 0)
{
    /// <summary>构造回落决策。</summary>
    /// <param name="reason">回落原因。</param>
    /// <param name="statusCode">HTTP 状态码（可空）。</param>
    public static AutomationDecision Fallback(string reason, int statusCode = 0) =>
        new(AutomationDecisionKind.Fallback, reason, statusCode);
}

/// <summary>转发器分发器（M21）：有界队列、并发 1–16、队满丢弃计数、连续失败熔断 30 秒。</summary>
public interface IForwarderDispatcher
{
    /// <summary>是否运行中。</summary>
    bool IsRunning { get; }

    /// <summary>当前转发目标地址（未启动为空串）。</summary>
    string TargetUrl { get; }

    /// <summary>运行计数快照。</summary>
    ForwarderStats Stats { get; }

    /// <summary>启动并取得转发器接管权。</summary>
    /// <param name="targetUrl">转发目标（http / https 绝对 URL）。</param>
    /// <param name="concurrency">并发数（1–16）。</param>
    /// <param name="queueCapacity">队列上限（1–100000）。</param>
    /// <param name="ct">取消令牌。</param>
    Task StartAsync(string targetUrl, int concurrency, int queueCapacity, CancellationToken ct = default);

    /// <summary>停止并释放接管权（幂等）。</summary>
    /// <param name="ct">取消令牌。</param>
    Task StopAsync(CancellationToken ct = default);

    /// <summary>发送固定样例转发（测试目标，不影响运行态与计数）。</summary>
    /// <param name="targetUrl">目标地址。</param>
    /// <param name="ct">取消令牌。</param>
    Task<AutomationDispatchResult> TestAsync(string targetUrl, CancellationToken ct = default);

    /// <summary>非阻塞入队；未启动 / 熔断 / 队满返回 <c>false</c> 并计数。</summary>
    /// <param name="payloadJson">转发 JSON 载荷。</param>
    bool Enqueue(string payloadJson);

    /// <summary>排空当前队列（按并发上限发送）。</summary>
    /// <param name="ct">取消令牌。</param>
    Task FlushAsync(CancellationToken ct = default);
}

/// <summary>自动化规则存储（WebHook / 转发器规则，内存实现）。</summary>
public interface IAutomationRuleStore
{
    /// <summary>按接管域取规则快照（按序号升序）。</summary>
    /// <param name="domain">接管域。</param>
    IReadOnlyList<AutomationRule> Snapshot(AutomationDomain domain);

    /// <summary>新增规则（名称 / 条件为空白时给默认值）。</summary>
    /// <param name="domain">接管域。</param>
    /// <param name="name">规则名。</param>
    /// <param name="match">匹配条件。</param>
    AutomationRule Add(AutomationDomain domain, string? name, string? match);

    /// <summary>更新规则（按 Id）。</summary>
    /// <param name="rule">新规则。</param>
    bool Update(AutomationRule rule);

    /// <summary>删除规则。</summary>
    /// <param name="id">规则 Id。</param>
    bool Remove(Guid id);

    /// <summary>上移 / 下移（delta = -1 / +1）。</summary>
    /// <param name="id">规则 Id。</param>
    /// <param name="delta">位移。</param>
    bool Move(Guid id, int delta);

    /// <summary>批量启用 / 停用。</summary>
    /// <param name="ids">规则 Id 集合。</param>
    /// <param name="enabled">目标状态。</param>
    int SetEnabled(IEnumerable<Guid> ids, bool enabled);

    /// <summary>批量删除。</summary>
    /// <param name="ids">规则 Id 集合。</param>
    int RemoveMany(IEnumerable<Guid> ids);

    /// <summary>恢复该域默认规则（内置规则接管时的基准）。</summary>
    /// <param name="domain">接管域。</param>
    void RestoreDefaults(AutomationDomain domain);
}
