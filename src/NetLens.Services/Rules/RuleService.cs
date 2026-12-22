namespace NetLens.Services.Rules;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 规则编排服务（主文档 §5 <c>RuleService</c>）：组合 <see cref="IRuleStore"/> 与 <see cref="IBreakpointController"/>，
/// 提供规则列表/校验保存/启停/删除/热加载、断点等待放行与脚本宿主清单。
/// 重写引擎、脚本宿主、原始包拦截与自动回复器尚未接入：对应能力如实回报不可用，不伪造命中。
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
    private readonly ScriptHostInfo[] _scriptHosts = ScriptHostList;

    /// <summary>构造规则服务。</summary>
    /// <param name="store">规则存储契约。</param>
    /// <param name="breakpoints">断点控制契约。</param>
    public RuleService(IRuleStore store, IBreakpointController breakpoints)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(breakpoints);
        _store = store;
        _breakpoints = breakpoints;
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
