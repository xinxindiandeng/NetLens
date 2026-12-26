namespace NetLens.UI;

using NetLens.Application.Rules;
using NetLens.Kernel.Models;
using NetLens.Services.Rules;

/// <summary>规则面板表单映射的 UI 侧转发（实现已上移至应用层 <see cref="RulePanelMapper"/>，避免 UI / 用例两份逻辑漂移）。</summary>
internal static class RulePanelMapping
{
    /// <inheritdoc cref="RulePanelMapper.TryBuild"/>
    public static bool TryBuild(
        string panelId,
        Guid id,
        string name,
        IReadOnlyList<string> values,
        int priority,
        out RuleDefinition? rule,
        out string? error) =>
        RulePanelMapper.TryBuild(panelId, id, name, values, priority, out rule, out error);

    /// <inheritdoc cref="RulePanelMapper.Describe"/>
    public static string[] Describe(string panelId, RuleDefinition rule) =>
        RulePanelMapper.Describe(panelId, rule);

    /// <inheritdoc cref="RulePanelMapper.ModifierSummary"/>
    public static string ModifierSummary(RuleDefinition rule) =>
        RulePanelMapper.ModifierSummary(rule);

    /// <inheritdoc cref="RulePanelMapper.DescribeReport"/>
    public static string DescribeReport(RulePreviewReport report) =>
        RulePanelMapper.DescribeReport(report);
}
