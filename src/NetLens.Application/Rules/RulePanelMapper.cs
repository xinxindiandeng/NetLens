namespace NetLens.Application.Rules;

using System.Globalization;
using System.Text.Json;
using NetLens.Kernel.Models;
using NetLens.Services.Rules;

/// <summary>
/// 四个规则面板（拦截 / 修改 / 回复 / 重定向）与 <see cref="RuleDefinition"/> 的双向映射：
/// 面板表单字段 ↔ 规则条件与数据驱动动作（<c>breakpoint</c> / <c>rewrite-request</c> / <c>mock-response</c> / <c>redirect</c>）。
/// 只做纯映射与必填校验，不碰存储与界面；规则用标签 <c>标签 = 面板 Id</c> 归类。
/// </summary>
public static class RulePanelMapper
{
    /// <summary>把面板表单映射成可保存的规则；失败时返回中文原因（空值 / 不支持的目标字段等）。</summary>
    /// <param name="panelId">面板 Id（intercept / modifier / responder / redirect）。</param>
    /// <param name="id">规则 Id（新规则为 <see cref="Guid.Empty"/>，交由服务分配）。</param>
    /// <param name="name">规则名。</param>
    /// <param name="values">字段值（顺序同 面板字段定义顺序）。</param>
    /// <param name="priority">优先级（数值越大越先评估）。</param>
    /// <param name="rule">映射出的规则（失败时为 <c>null</c>）。</param>
    /// <param name="error">失败原因（成功时为 <c>null</c>）。</param>
    public static bool TryBuild(
        string panelId,
        Guid id,
        string name,
        IReadOnlyList<string> values,
        int priority,
        out RuleDefinition? rule,
        out string? error)
    {
        rule = null;
        error = null;
        if (name.Trim().Length == 0)
        {
            error = "规则名不能为空。";
            return false;
        }

        var fields = values.Select(static value => value.Trim()).ToArray();
        var baseRule = new RuleDefinition
        {
            // 新规则（Guid.Empty）当场分配 Id：保存后界面能直接启停 / 排序 / 删除
            Id = id == Guid.Empty ? Guid.NewGuid() : id,
            Name = name.Trim(),
            Enabled = true,
            Priority = priority,
            Scope = RuleScope.AppPlane,
            Phase = RulePhase.Both,
            Tags = [panelId],
        };

        switch (panelId)
        {
            case "intercept":
                rule = baseRule with
                {
                    Phase = RulePhase.Request,
                    Condition = new RuleCondition { PathRegex = Block(fields, 0) },
                    Actions = [Action("breakpoint")],
                };
                return true;
            case "modifier":
                return TryBuildModifier(baseRule, fields, out rule, out error);
            case "responder":
                rule = baseRule with
                {
                    Phase = RulePhase.Request,
                    Condition = new RuleCondition { PathRegex = Block(fields, 0) },
                    Actions =
                    [
                        Action("mock-response", new Dictionary<string, object?>
                        {
                            ["statusCode"] = 200,
                            ["body"] = Block(fields, 1),
                        }),
                    ],
                };
                return true;
            case "redirect":
                rule = baseRule with
                {
                    Actions =
                    [
                        Action("redirect", new Dictionary<string, object?>
                        {
                            ["protocol"] = Block(fields, 0),
                            ["from"] = Block(fields, 1),
                            ["to"] = Block(fields, 2),
                        }),
                    ],
                };
                return true;
            default:
                error = $"未知规则面板：{panelId}。";
                return false;
        }
    }

    /// <summary>把规则还原成面板字段值（用于填充表单与条件列）。</summary>
    /// <param name="panelId">面板 Id。</param>
    /// <param name="rule">规则定义。</param>
    public static string[] Describe(string panelId, RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var parameters = FirstParameters(rule);
        return panelId switch
        {
            "intercept" => [rule.Condition.PathRegex ?? string.Empty],
            "responder" => [rule.Condition.PathRegex ?? string.Empty, ReadString(parameters, "body")],
            "redirect" =>
            [
                ReadString(parameters, "protocol"),
                ReadString(parameters, "from"),
                ReadString(parameters, "to"),
            ],
            "modifier" => DescribeModifier(parameters),
            _ => [],
        };
    }

    /// <summary>修改器规则的命中说明（编辑态展示用）：目标字段 · 操作 · 值。</summary>
    /// <param name="rule">规则定义。</param>
    public static string ModifierSummary(RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var parameters = FirstParameters(rule);
        return string.Join(" · ", DescribeModifier(parameters).Where(static value => value.Length > 0));
    }

    private static JsonElement FirstParameters(RuleDefinition rule) =>
        rule.Actions.FirstOrDefault(static action => action.Enabled) is { } action ? action.Parameters : default;

    private static bool TryBuildModifier(
        RuleDefinition baseRule,
        string[] fields,
        out RuleDefinition? rule,
        out string? error)
    {
        rule = null;
        error = null;
        var target = fields.Length > 0 ? fields[0] : string.Empty;
        var operation = fields.Length > 1 ? fields[1] : string.Empty;
        var value = fields.Length > 2 ? fields[2] : string.Empty;
        if (target.Length == 0)
        {
            error = "目标字段不能为空（支持 url / body / header:名称）。";
            return false;
        }

        var remove = operation is "删除" or "remove" or "delete";
        var parameters = new Dictionary<string, object?>();
        if (target.StartsWith("header:", StringComparison.OrdinalIgnoreCase))
        {
            var header = target[7..].Trim();
            if (header.Length == 0)
            {
                error = "header: 后需要具体请求头名称，如 header:User-Agent。";
                return false;
            }

            if (remove)
            {
                parameters["headersToRemove"] = new[] { header };
            }
            else
            {
                if (value.Length == 0)
                {
                    error = $"请求头 {header} 的新值不能为空。";
                    return false;
                }

                parameters["headers"] = new Dictionary<string, string> { [header] = value };
            }
        }
        else if (target is "url" or "path" or "body")
        {
            if (remove)
            {
                error = $"{target} 不支持删除；可改成替换为空字符串或选择 header:名称。";
                return false;
            }

            if (value.Length == 0)
            {
                error = $"{target} 的新值不能为空。";
                return false;
            }

            parameters[target == "path" ? "url" : target] = value;
        }
        else
        {
            error = "目标字段只支持 url / path / body / header:名称。";
            return false;
        }

        rule = baseRule with
        {
            Phase = RulePhase.Request,
            Actions = [Action("rewrite-request", parameters)],
        };
        return true;
    }

    private static string[] DescribeModifier(JsonElement parameters)
    {
        if (TryReadObject(parameters, "headers") is { } headers)
        {
            foreach (var header in headers)
            {
                return ["header:" + header.Key, "替换", header.Value];
            }
        }

        if (TryReadArray(parameters, "headersToRemove") is { Count: > 0 } names)
        {
            return ["header:" + names[0], "删除", string.Empty];
        }

        if (parameters.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "url", "body" })
            {
                if (parameters.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String)
                {
                    return [name, "替换", element.GetString() ?? string.Empty];
                }
            }
        }

        return ["", "", ""];
    }

    private static Dictionary<string, string>? TryReadObject(JsonElement parameters, string name)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty(name, out var element)
            || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : property.Value.ToString();
        }

        return result;
    }

    private static List<string>? TryReadArray(JsonElement parameters, string name)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty(name, out var element)
            || element.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return element.EnumerateArray()
            .Where(static item => item.ValueKind == JsonValueKind.String)
            .Select(static item => item.GetString() ?? string.Empty)
            .ToList();
    }

    private static string ReadString(JsonElement parameters, string name) =>
        parameters.ValueKind == JsonValueKind.Object
        && parameters.TryGetProperty(name, out var element)
        && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? string.Empty
            : string.Empty;

    private static ActionDescriptor Action(string type, object? parameters = null) =>
        new(type, parameters is null ? default : JsonSerializer.SerializeToElement(parameters));

    private static string Block(string[] fields, int index) =>
        index < fields.Length ? fields[index] : string.Empty;

    /// <summary>试跑状态文案（不含敏感载荷）。</summary>
    /// <param name="report">试跑报告。</param>
    public static string DescribeReport(RulePreviewReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!report.IsAvailable)
        {
            return $"失败：{report.UnavailableReason}";
        }

        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"试跑 {report.Exchanges} 个事务：{report.MatchedExchanges} 个事务命中；仅评估，不改真实流量。");
        return report.Summaries.Count == 0 ? text : $"{text} 例：{report.Summaries[0]}";
    }
}
