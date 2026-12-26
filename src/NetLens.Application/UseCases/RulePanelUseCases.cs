namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Rules;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Rules;

/// <summary>保存规则面板规则命令（Id 为空表示新建）。</summary>
/// <param name="Id">规则标识（<see cref="Guid.Empty"/> 新建）。</param>
/// <param name="Name">规则名。</param>
/// <param name="Values">表单字段值（顺序同面板字段定义）。</param>
/// <param name="Priority">优先级（数值越大越先评估）。</param>
public sealed record SavePanelRuleCommand(Guid Id, string Name, IReadOnlyList<string> Values, int Priority = 0);

/// <summary>启用 / 停用规则面板规则命令。</summary>
/// <param name="Id">规则标识。</param>
/// <param name="Enabled">是否启用。</param>
public sealed record SetPanelRuleEnabledCommand(Guid Id, bool Enabled);

/// <summary>删除规则面板规则命令。</summary>
/// <param name="Id">规则标识。</param>
public sealed record DeletePanelRuleCommand(Guid Id);

/// <summary>
/// 规则面板用例公共骨架（§6.1 / UI 规范 §26.4.3 / §26.4.4 / §26.4.7 / §26.4.9）：
/// 列表（按标签归属当前面板）、保存（表单 → <see cref="RulePanelMapper"/> → <see cref="RuleService"/> 校验落盘）、
/// 启停与删除；规则统一落 <c>IRuleStore</c>，转发侧接线状态由服务负责，不在此处假装生效。
/// </summary>
public abstract class RulePanelUseCaseBase
{
    private readonly RuleService _rules;
    private readonly UseCaseRunner _runner;

    /// <summary>由面板标识、规则服务与用例执行器构造。</summary>
    /// <param name="panelId">面板标识（intercept / modifier / responder / redirect）。</param>
    /// <param name="rules">规则服务（校验 / 落盘 / 命中计数）。</param>
    /// <param name="runner">用例执行器。</param>
    protected RulePanelUseCaseBase(string panelId, RuleService rules, UseCaseRunner runner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(runner);
        PanelId = panelId;
        _rules = rules;
        _runner = runner;
    }

    /// <summary>面板标识。</summary>
    public string PanelId { get; }

    /// <summary>列出归属当前面板的全部规则（顺序同存储快照）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<RulePanelRuleDto>>> ListAsync(CancellationToken ct) =>
        _runner.RunAsync(
            $"list-{PanelId}-rules",
            token =>
            {
                token.ThrowIfCancellationRequested();
                IReadOnlyList<RulePanelRuleDto> list =
                [
                    .. _rules.List()
                        .Where(rule => rule.Tags.Contains(PanelId, StringComparer.OrdinalIgnoreCase))
                        .Select(ToDto),
                ];
                return Task.FromResult(Result<IReadOnlyList<RulePanelRuleDto>>.Success(list));
            },
            ct);

    /// <summary>保存规则（表单校验失败或存储校验失败返回中文原因的 Validation / 对应错误）。</summary>
    /// <param name="command">保存命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<RulePanelRuleDto>> SaveAsync(SavePanelRuleCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            $"save-{PanelId}-rule",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var values = command.Values ?? [];
                if (!RulePanelMapper.TryBuild(PanelId, command.Id, command.Name ?? string.Empty, values, command.Priority, out var rule, out var error) || rule is null)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.rule.invalid_panel_rule", error ?? "规则表单非法。"));
                }

                // 编辑既有规则时保留原启停状态；新建规则默认启用（与面板「保存即生效」一致）。
                var existing = command.Id == Guid.Empty
                    ? null
                    : _rules.List().FirstOrDefault(item => item.Id == command.Id);
                if (existing is not null)
                {
                    rule = rule with { Enabled = existing.Enabled };
                }

                var saved = await _rules.ValidateAndSaveAsync(rule, token).ConfigureAwait(false);
                if (!saved.IsSuccess)
                {
                    throw new NetLensException(saved.Error ?? new ErrorInfo(ErrorKind.Validation, "app.rule.save_failed", "规则保存失败。"));
                }

                return Result<RulePanelRuleDto>.Success(ToDto(rule));
            },
            ct);
    }

    /// <summary>启用 / 停用规则；规则不存在返回 NotFound。</summary>
    /// <param name="command">启停命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<RulePanelRuleDto>> SetEnabledAsync(SetPanelRuleEnabledCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            $"set-{PanelId}-rule-enabled",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var changed = await _rules.SetEnabledAsync(command.Id, command.Enabled, token).ConfigureAwait(false);
                if (!changed.IsSuccess)
                {
                    throw new NetLensException(changed.Error ?? new ErrorInfo(ErrorKind.NotFound, "rule.not_found", "规则不存在。"));
                }

                var rule = _rules.List().FirstOrDefault(item => item.Id == command.Id)
                    ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "rule.not_found", $"规则不存在：{command.Id}。"));
                return Result<RulePanelRuleDto>.Success(ToDto(rule));
            },
            ct);
    }

    /// <summary>删除规则；规则不存在返回 NotFound。</summary>
    /// <param name="command">删除命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> DeleteAsync(DeletePanelRuleCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            $"delete-{PanelId}-rule",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var deleted = await _rules.DeleteAsync(command.Id, token).ConfigureAwait(false);
                if (!deleted.IsSuccess)
                {
                    throw new NetLensException(deleted.Error ?? new ErrorInfo(ErrorKind.NotFound, "rule.not_found", "规则不存在。"));
                }

                return Result<bool>.Success(true);
            },
            ct);
    }

    private RulePanelRuleDto ToDto(RuleDefinition rule) =>
        new(rule.Id, rule.Name, RulePanelMapper.Describe(PanelId, rule), rule.Priority, rule.Enabled, _rules.HitCount(rule.Id));
}

/// <summary>用例：拦截器规则面板（§26.4.3）规则列表 / 保存 / 启停 / 删除。</summary>
public sealed class ManageInterceptRulesUseCase : RulePanelUseCaseBase
{
    /// <summary>面板标识。</summary>
    public const string Id = "intercept";

    /// <summary>构造用例。</summary>
    /// <param name="rules">规则服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ManageInterceptRulesUseCase(RuleService rules, UseCaseRunner runner)
        : base(Id, rules, runner)
    {
    }
}

/// <summary>用例：修改器规则面板（§26.4.4）规则列表 / 保存 / 启停 / 删除。</summary>
public sealed class ManageModifierRulesUseCase : RulePanelUseCaseBase
{
    /// <summary>面板标识。</summary>
    public const string Id = "modifier";

    /// <summary>构造用例。</summary>
    /// <param name="rules">规则服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ManageModifierRulesUseCase(RuleService rules, UseCaseRunner runner)
        : base(Id, rules, runner)
    {
    }
}

/// <summary>用例：回复器规则面板（§26.4.7）规则列表 / 保存 / 启停 / 删除。</summary>
public sealed class ManageResponderRulesUseCase : RulePanelUseCaseBase
{
    /// <summary>面板标识。</summary>
    public const string Id = "responder";

    /// <summary>构造用例。</summary>
    /// <param name="rules">规则服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ManageResponderRulesUseCase(RuleService rules, UseCaseRunner runner)
        : base(Id, rules, runner)
    {
    }
}

/// <summary>用例：重定向规则面板（§26.4.9）规则列表 / 保存 / 启停 / 删除。</summary>
public sealed class ManageRedirectRulesUseCase : RulePanelUseCaseBase
{
    /// <summary>面板标识。</summary>
    public const string Id = "redirect";

    /// <summary>构造用例。</summary>
    /// <param name="rules">规则服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ManageRedirectRulesUseCase(RuleService rules, UseCaseRunner runner)
        : base(Id, rules, runner)
    {
    }
}
