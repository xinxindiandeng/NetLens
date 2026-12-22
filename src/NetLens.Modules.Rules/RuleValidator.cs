namespace NetLens.Modules.Rules;

using System.Text.Json;
using System.Text.RegularExpressions;
using NetLens.Kernel.Models;

/// <summary>规则静态校验：名称、ID、作用平面与阶段一致性、正则合法性与取值范围、动作结构。</summary>
public static class RuleValidator
{
    /// <summary>规则名最大长度。</summary>
    public const int MaxNameLength = 100;

    /// <summary>单条规则最多动作数。</summary>
    public const int MaxActions = 64;

    /// <summary>单个标签最大长度。</summary>
    public const int MaxTagLength = 32;

    /// <summary>校验规则；返回错误说明列表（空表示通过）。</summary>
    /// <param name="rule">规则定义。</param>
    public static IReadOnlyList<string> Validate(RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var errors = new List<string>();
        if (rule.Id == Guid.Empty)
        {
            errors.Add("规则 ID 不能为空。");
        }

        var name = rule.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            errors.Add("规则名不能为空。");
        }
        else if (name.Length > MaxNameLength)
        {
            errors.Add($"规则名过长（最多 {MaxNameLength} 字符）。");
        }

        ValidateScopePhase(rule.Scope, rule.Phase, errors);
        ValidateCondition(rule.Condition ?? new RuleCondition(), "条件", errors);
        ValidateActions(rule.Actions, errors);
        ValidateTags(rule.Tags, errors);
        return errors;
    }

    private static void ValidateScopePhase(RuleScope scope, RulePhase phase, List<string> errors)
    {
        switch (scope)
        {
            case RuleScope.AppPlane when phase == RulePhase.Packet:
                errors.Add("应用平面规则仅支持 Request / Response / Both 阶段。");
                break;
            case RuleScope.RawPlane when phase is RulePhase.Request or RulePhase.Response:
                errors.Add("原始包平面规则仅支持 Packet / Both 阶段。");
                break;
        }
    }

    private static void ValidateCondition(RuleCondition condition, string path, List<string> errors)
    {
        ValidateRegex(condition.PathRegex, $"{path}.PathRegex", errors);
        ValidateRegex(condition.RequestBodyRegex, $"{path}.RequestBodyRegex", errors);
        ValidateRegex(condition.ResponseBodyRegex, $"{path}.ResponseBodyRegex", errors);
        ValidateRegex(condition.PayloadRegex, $"{path}.PayloadRegex", errors);
        ValidateHeaders(condition.RequestHeaders, $"{path}.RequestHeaders", errors);
        ValidateHeaders(condition.ResponseHeaders, $"{path}.ResponseHeaders", errors);

        if (condition.MinStatus is { } minStatus && minStatus is < 100 or > 599)
        {
            errors.Add($"{path}.MinStatus 超出范围（100–599）：{minStatus}。");
        }

        if (condition.MaxStatus is { } maxStatus && maxStatus is < 100 or > 599)
        {
            errors.Add($"{path}.MaxStatus 超出范围（100–599）：{maxStatus}。");
        }

        if (condition is { MinStatus: { } low, MaxStatus: { } high } && low > high)
        {
            errors.Add($"{path} 状态码下限 {low} 大于上限 {high}。");
        }

        if (condition.MinPacketSize is < 0)
        {
            errors.Add($"{path}.MinPacketSize 不能为负：{condition.MinPacketSize}。");
        }

        if (condition.MaxPacketSize is < 0)
        {
            errors.Add($"{path}.MaxPacketSize 不能为负：{condition.MaxPacketSize}。");
        }

        if (condition is { MinPacketSize: { } minSize, MaxPacketSize: { } maxSize } && minSize > maxSize)
        {
            errors.Add($"{path} 包长下限 {minSize} 大于上限 {maxSize}。");
        }

        if (condition.And is not null)
        {
            ValidateCondition(condition.And, $"{path}.And", errors);
        }

        if (condition.Or is not null)
        {
            ValidateCondition(condition.Or, $"{path}.Or", errors);
        }

        if (condition.Not is not null)
        {
            ValidateCondition(condition.Not, $"{path}.Not", errors);
        }
    }

    private static void ValidateHeaders(IReadOnlyList<HeaderCondition>? headers, string path, List<string> errors)
    {
        if (headers is null)
        {
            return;
        }

        for (var index = 0; index < headers.Count; index++)
        {
            var header = headers[index];
            if (header is null || string.IsNullOrWhiteSpace(header.Name))
            {
                errors.Add($"{path}[{index}].Name 不能为空。");
                continue;
            }

            if (header.MustExist && header.IsRegex)
            {
                if (string.IsNullOrEmpty(header.ValuePattern))
                {
                    errors.Add($"{path}[{index}] 正则模式不能为空。");
                }
                else
                {
                    ValidateRegex(header.ValuePattern, $"{path}[{index}].ValuePattern", errors);
                }
            }
        }
    }

    private static void ValidateRegex(string? pattern, string path, List<string> errors)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException ex)
        {
            errors.Add($"{path} 不是合法正则：{ex.Message}");
        }
    }

    private static void ValidateActions(IReadOnlyList<ActionDescriptor>? actions, List<string> errors)
    {
        if (actions is null || actions.Count == 0)
        {
            errors.Add("规则至少需要一个动作。");
            return;
        }

        if (actions.Count > MaxActions)
        {
            errors.Add($"动作数量过多（最多 {MaxActions} 个）。");
        }

        for (var index = 0; index < actions.Count; index++)
        {
            var action = actions[index];
            if (action is null || string.IsNullOrWhiteSpace(action.Type))
            {
                errors.Add($"动作[{index}].Type 不能为空。");
                continue;
            }

            if (action.Parameters.ValueKind != JsonValueKind.Undefined
                && action.Parameters.ValueKind != JsonValueKind.Null
                && action.Parameters.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"动作[{index}].Parameters 必须是 JSON 对象。");
            }
        }
    }

    private static void ValidateTags(IReadOnlyList<string>? tags, List<string> errors)
    {
        if (tags is null)
        {
            return;
        }

        for (var index = 0; index < tags.Count; index++)
        {
            var tag = tags[index];
            if (string.IsNullOrWhiteSpace(tag))
            {
                errors.Add($"标签[{index}] 不能为空。");
            }
            else if (tag.Trim().Length > MaxTagLength)
            {
                errors.Add($"标签[{index}] 过长（最多 {MaxTagLength} 字符）。");
            }
        }
    }
}
