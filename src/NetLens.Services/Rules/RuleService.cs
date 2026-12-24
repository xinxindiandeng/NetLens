namespace NetLens.Services.Rules;

using System.Collections.Concurrent;
using System.Diagnostics;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 规则编排服务（主文档 §5 <c>RuleService</c>）：组合 <see cref="IRuleStore"/>、<see cref="IBreakpointController"/>
/// 与可选的 <see cref="IRewriteEngine"/>，提供规则列表/校验保存/启停/删除/热加载、断点等待放行、脚本宿主清单，
/// 以及把已保存规则在给定 HTTP 事务上试跑（<see cref="PreviewAsync"/>）并累计每条规则的命中次数。
/// 试跑只评估、不改真实流量；脚本宿主 / 原始包拦截 / 自动回复器仍未接入，对应能力如实回报不可用。
/// </summary>
public sealed class RuleService
{
    private const string ScriptHostsUnavailable = "脚本宿主未接入：当前版本未包含可用的脚本执行模块（NetLens.Modules.Scripts）。";

    private static readonly ScriptHostInfo[] ScriptHostList =
    [
        new("csharp", "C# 脚本（Roslyn）", false, "规则动作用脚本", ScriptHostsUnavailable),
        new("python", "Python 脚本", false, "规则动作用脚本", ScriptHostsUnavailable),
        new("javascript", "JavaScript（Jint）", false, "规则动作用脚本", ScriptHostsUnavailable),
    ];

    private readonly IRuleStore _store;
    private readonly IBreakpointController _breakpoints;
    private readonly IRewriteEngine? _rewrite;
    private readonly ConcurrentDictionary<Guid, long> _hits = new();
    private readonly ScriptHostInfo[] _scriptHosts = ScriptHostList;

    /// <summary>构造规则服务。</summary>
    /// <param name="store">规则存储契约。</param>
    /// <param name="breakpoints">断点控制契约。</param>
    /// <param name="rewrite">重写引擎（可选；提供时 <see cref="PreviewAsync"/> 可试跑并累计命中）。</param>
    public RuleService(IRuleStore store, IBreakpointController breakpoints, IRewriteEngine? rewrite = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(breakpoints);
        _store = store;
        _breakpoints = breakpoints;
        _rewrite = rewrite;
    }

    /// <summary>当前规则快照（存储决定排序：优先级降序、名称升序、ID 升序）。</summary>
    public IReadOnlyList<RuleDefinition> List() => _store.Snapshot();

    /// <summary>校验规则并保存：未分配 ID 时自动分配；校验失败返回 <see cref="ErrorKind.Validation"/>，不写入存储。</summary>
    /// <param name="rule">规则定义。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> ValidateAndSaveAsync(RuleDefinition rule, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ct.ThrowIfCancellationRequested();
        var normalized = rule.Id == Guid.Empty ? rule with { Id = Guid.NewGuid() } : rule;
        var errors = await _store.ValidateAsync(normalized, ct).ConfigureAwait(false);
        if (errors.Count > 0)
        {
            return Result.Fail(new ErrorInfo(ErrorKind.Validation, "rule.invalid", string.Join("；", errors)));
        }

        try
        {
            await _store.UpsertAsync(normalized, ct).ConfigureAwait(false);
        }
        catch (NetLensException ex) when (ex.Error.Kind == ErrorKind.Validation)
        {
            return Result.Fail(ex.Error);
        }

        return Result.Ok();
    }

    /// <summary>启用/停用规则；规则不存在返回 <see cref="ErrorKind.NotFound"/>。</summary>
    /// <param name="ruleId">规则 ID。</param>
    /// <param name="enabled">是否启用。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> SetEnabledAsync(Guid ruleId, bool enabled, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ruleId == Guid.Empty)
        {
            return Result.Fail(new ErrorInfo(ErrorKind.Validation, "rule.invalid_id", "规则 ID 不能为空。"));
        }

        var existing = Find(ruleId);
        if (existing is null)
        {
            return RuleNotFound(ruleId);
        }

        if (existing.Enabled == enabled)
        {
            return Result.Ok();
        }

        try
        {
            await _store.UpsertAsync(existing with { Enabled = enabled }, ct).ConfigureAwait(false);
        }
        catch (NetLensException ex) when (ex.Error.Kind == ErrorKind.Validation)
        {
            return Result.Fail(ex.Error);
        }

        return Result.Ok();
    }

    /// <summary>按 ID 删除规则；规则不存在返回 <see cref="ErrorKind.NotFound"/>。</summary>
    /// <param name="ruleId">规则 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> DeleteAsync(Guid ruleId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ruleId == Guid.Empty)
        {
            return Result.Fail(new ErrorInfo(ErrorKind.Validation, "rule.invalid_id", "规则 ID 不能为空。"));
        }

        if (Find(ruleId) is null)
        {
            return RuleNotFound(ruleId);
        }

        await _store.DeleteAsync(ruleId, ct).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>从持久化来源重新加载规则（由存储实现决定语义）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> ReloadAsync(CancellationToken ct)
    {
        try
        {
            await _store.ReloadAsync(ct).ConfigureAwait(false);
            return Result.Ok();
        }
        catch (NetLensException ex)
        {
            return Result.Fail(ex.Error);
        }
    }

    /// <summary>进入断点等待：阻塞直到放行、中止或超时自动放行。</summary>
    /// <param name="request">断点请求。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<BreakpointDecision> WaitAtBreakpointAsync(BreakpointRequest request, CancellationToken ct) =>
        _breakpoints.WaitAsync(request, ct);

    /// <summary>放行指定断点暂停（可携带修改）；暂停不存在时抛出带 <c>app.rule.breakpoint_not_found</c> 的 <see cref="NetLensException"/>。</summary>
    /// <param name="pauseId">断点暂停 ID。</param>
    /// <param name="edit">放行修改（空表示原样放行）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task ResumeAsync(Guid pauseId, BreakpointEdit? edit, CancellationToken ct) =>
        _breakpoints.ResumeAsync(pauseId, edit, ct);

    /// <summary>中止指定断点暂停；暂停不存在时抛出带 <c>app.rule.breakpoint_not_found</c> 的 <see cref="NetLensException"/>。</summary>
    /// <param name="pauseId">断点暂停 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public Task AbortAsync(Guid pauseId, CancellationToken ct) =>
        _breakpoints.AbortAsync(pauseId, ct);

    /// <summary>当前处于等待中的断点会话快照。</summary>
    public IReadOnlyList<BreakpointSession> ActiveBreakpoints => _breakpoints.Active;

    /// <summary>可用脚本宿主清单（脚本模块未接入时全部为不可用并附带原因）。</summary>
    public IReadOnlyList<ScriptHostInfo> ScriptHosts() => _scriptHosts;

    /// <summary>某条规则累计命中次数（来自 <see cref="PreviewAsync"/> 的真实评估）。</summary>
    /// <param name="ruleId">规则 ID。</param>
    public long HitCount(Guid ruleId) => _hits.TryGetValue(ruleId, out var hits) ? hits : 0;

    /// <summary>全部规则的累计命中次数快照。</summary>
    public IReadOnlyDictionary<Guid, long> HitCounts => new Dictionary<Guid, long>(_hits);

    /// <summary>
    /// 把已保存的启用规则在给定 HTTP 事务上试跑（先请求阶段、再响应阶段），累计每条规则的命中次数。
    /// 只评估不写回：调用方拿到的修改只用于预览；<see cref="IRewriteEngine"/> 未接入时返回带原因的不可用报告。
    /// </summary>
    /// <param name="exchanges">待试跑的 HTTP 事务（来自会话查询）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<RulePreviewReport> PreviewAsync(IReadOnlyList<HttpExchangeContext> exchanges, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        ct.ThrowIfCancellationRequested();
        if (_rewrite is null)
        {
            return new RulePreviewReport(0, 0, 0, TimeSpan.Zero, [], "重写引擎未接入：无法试跑规则。");
        }

        var started = Stopwatch.StartNew();
        var matchedExchanges = 0;
        var mutations = 0;
        var summaries = new List<string>();
        foreach (var exchange in exchanges)
        {
            ct.ThrowIfCancellationRequested();
            var request = await _rewrite.ApplyRequestAsync(exchange, ct).ConfigureAwait(false);
            var response = exchange.Response is null
                ? null
                : await _rewrite.ApplyResponseAsync(exchange with { Request = request.Request ?? exchange.Request }, ct).ConfigureAwait(false);

            // 请求与响应两个阶段的修改都计入命中；同一规则在一个事务里只累计一次（按规则去重更接近"命中条数"）
            var ruleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mutation in request.Mutations.Concat(response?.Mutations ?? []))
            {
                ruleIds.Add(mutation.RuleId);
                AddSummary(summaries, mutation.Summary);
                mutations++;
            }

            CountHits(ruleIds);
            if (ruleIds.Count > 0)
            {
                matchedExchanges++;
            }
        }

        started.Stop();
        return new RulePreviewReport(exchanges.Count, matchedExchanges, mutations, started.Elapsed, summaries, null);
    }

    private void CountHits(IEnumerable<string> ruleIds)
    {
        foreach (var text in ruleIds)
        {
            if (Guid.TryParseExact(text, "N", out var id))
            {
                _hits.AddOrUpdate(id, 1, static (_, current) => current + 1);
            }
        }
    }

    private static void AddSummary(List<string> summaries, string summary)
    {
        const int maxSummaries = 20;
        if (summaries.Count < maxSummaries && summary.Length > 0 && !summaries.Contains(summary))
        {
            summaries.Add(summary);
        }
    }

    private RuleDefinition? Find(Guid ruleId)
    {
        foreach (var rule in _store.Snapshot())
        {
            if (rule.Id == ruleId)
            {
                return rule;
            }
        }

        return null;
    }

    private static Result RuleNotFound(Guid ruleId) =>
        Result.Fail(new ErrorInfo(ErrorKind.NotFound, "rule.not_found", $"规则不存在：{ruleId}。"));
}
