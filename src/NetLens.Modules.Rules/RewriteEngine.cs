namespace NetLens.Modules.Rules;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 应用层重写引擎（主文档 §4.5 <c>RewriteEngine</c>）：按 <see cref="IRuleStore"/> 快照顺序（优先级降序）评估应用平面规则，
/// 对请求/响应应用 <c>rewrite-request</c> / <c>rewrite-response</c> 动作并产出 <see cref="MutationRecord"/>；
/// 也支持只执行单条一次性规则（<see cref="ApplyRuleAsync"/>，<see cref="ModificationChannel.ProxyRewrite"/> 通道用，不写入规则存储）。
/// </summary>
public sealed class RewriteEngine : IRewriteEngine
{
    private readonly IRuleStore? _store;
    private readonly IClock _clock;

    /// <summary>构造重写引擎。</summary>
    /// <param name="store">规则存储（可空；为空时 <see cref="ApplyRequestAsync"/> / <see cref="ApplyResponseAsync"/> 恒返回 <see cref="ActionOutcome.NoMatch"/>）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public RewriteEngine(IRuleStore? store = null, IClock? clock = null)
    {
        _store = store;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public ValueTask<RewriteOutcome> ApplyRequestAsync(HttpExchangeContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ApplyRules(context, requestPhase: true));
    }

    /// <inheritdoc />
    public ValueTask<RewriteOutcome> ApplyResponseAsync(HttpExchangeContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ApplyRules(context, requestPhase: false));
    }

    /// <inheritdoc />
    public ValueTask<RewriteOutcome> ApplyRuleAsync(HttpExchangeContext context, RuleDefinition rule, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rule);
        ct.ThrowIfCancellationRequested();
        var start = _clock.UtcNow;
        if (!rule.Enabled
            || rule.Scope != RuleScope.AppPlane
            || !RuleConditionMatcher.Matches(rule.Condition, context))
        {
            return ValueTask.FromResult(NoMatch(context, start));
        }

        if (!ApplyActions(rule, context, out var request, out var response, out var mutations))
        {
            return ValueTask.FromResult(NoMatch(context, start));
        }

        var outcome = new RewriteOutcome(
            ActionOutcome.Modified,
            BuildSummary(mutations),
            mutations,
            _clock.UtcNow - start,
            request ?? context.Request,
            response ?? context.Response);
        return ValueTask.FromResult(outcome);
    }

    private RewriteOutcome ApplyRules(HttpExchangeContext context, bool requestPhase)
    {
        var start = _clock.UtcNow;
        var snapshot = _store?.Snapshot() ?? [];
        var current = context;
        var mutations = new List<MutationRecord>();
        foreach (var rule in snapshot)
        {
            if (!rule.Enabled || rule.Scope != RuleScope.AppPlane)
            {
                continue;
            }

            var phaseMatches = requestPhase
                ? rule.Phase is RulePhase.Request or RulePhase.Both
                : rule.Phase is RulePhase.Response or RulePhase.Both;
            if (!phaseMatches || !RuleConditionMatcher.Matches(rule.Condition, current))
            {
                continue;
            }

            if (ApplyActions(rule, current, out var request, out var response, out var ruleMutations))
            {
                current = current with
                {
                    Request = request ?? current.Request,
                    Response = response ?? current.Response,
                };
                mutations.AddRange(ruleMutations);
                if (!rule.ContinueAfterMatch)
                {
                    break;
                }
            }
        }

        if (mutations.Count == 0)
        {
            return NoMatch(context, start);
        }

        return new RewriteOutcome(
            ActionOutcome.Modified,
            BuildSummary(mutations),
            mutations,
            _clock.UtcNow - start,
            current.Request,
            current.Response);
    }

    private bool ApplyActions(
        RuleDefinition rule,
        HttpExchangeContext context,
        out HttpRequestData? request,
        out HttpResponseData? response,
        out List<MutationRecord> mutations)
    {
        request = null;
        response = null;
        mutations = [];
        var currentRequest = context.Request;
        var currentResponse = context.Response;
        var requestChanged = false;
        var responseChanged = false;
        var now = _clock.UtcNow;
        foreach (var action in rule.Actions)
        {
            if (action is null || !action.Enabled)
            {
                continue;
            }

            if (string.Equals(action.Type, RewriteActions.RewriteRequestType, StringComparison.OrdinalIgnoreCase))
            {
                var before = currentRequest;
                if (RewriteActions.TryApplyRequest(action, currentRequest, out var rewritten, out var summary))
                {
                    currentRequest = rewritten;
                    requestChanged = true;
                    mutations.Add(CreateMutation(
                        rule,
                        now,
                        summary!,
                        before.Method + " " + before.Url + " " + before.Body.RawLength,
                        currentRequest.Method + " " + currentRequest.Url + " " + currentRequest.Body.RawLength));
                }
            }
            else if (string.Equals(action.Type, RewriteActions.RewriteResponseType, StringComparison.OrdinalIgnoreCase))
            {
                if (currentResponse is null)
                {
                    continue;
                }

                var before = currentResponse;
                if (RewriteActions.TryApplyResponse(action, currentResponse, out var rewritten, out var summary))
                {
                    currentResponse = rewritten;
                    responseChanged = true;
                    mutations.Add(CreateMutation(
                        rule,
                        now,
                        summary!,
                        before.StatusCode + " " + before.Body.RawLength,
                        currentResponse.StatusCode + " " + currentResponse.Body.RawLength));
                }
            }
        }

        if (requestChanged)
        {
            request = currentRequest;
        }

        if (responseChanged)
        {
            response = currentResponse;
        }

        return mutations.Count > 0;
    }

    private static MutationRecord CreateMutation(
        RuleDefinition rule,
        DateTimeOffset now,
        string summary,
        string before,
        string after) =>
        new(
            rule.Id.ToString("N"),
            rule.Name,
            now,
            MutationPlane.Application,
            Encoding.UTF8.GetByteCount(before),
            Encoding.UTF8.GetByteCount(after),
            summary,
            Encoding.UTF8.GetBytes(before),
            Encoding.UTF8.GetBytes(after));

    private static string BuildSummary(List<MutationRecord> mutations) =>
        string.Join("; ", mutations.Select(static mutation => mutation.Summary));

    private RewriteOutcome NoMatch(HttpExchangeContext context, DateTimeOffset start) =>
        new(
            ActionOutcome.NoMatch,
            "no rule matched",
            [],
            _clock.UtcNow - start,
            context.Request,
            context.Response);
}
