namespace NetLens.Modules.Classification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 着色规则引擎：启动时把每条启用的规则编译为 <see cref="ICompiledFilter"/>（编译失败记 CLS-2002 并跳过），
/// 解析时按 <see cref="ColorRule.Priority"/> 降序取首条命中。
/// </summary>
public sealed class ColorRuleEngine
{
    private const string Category = "NetLens.Modules.Classification.ColorRuleEngine";

    private readonly CompiledRule[] _rules;
    private readonly ILogSink _log;

    /// <summary>构造着色规则引擎；<paramref name="compile"/> 由调用方注入过滤器编译器（保持模块间零互引）。</summary>
    public ColorRuleEngine(IReadOnlyList<ColorRule> rules, Func<string, ICompiledFilter?> compile, ILogSink? log = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(compile);
        _log = log ?? NullLogSink.Instance;
        var compiled = new List<CompiledRule>(rules.Count);
        foreach (var rule in rules)
        {
            if (TryCompile(rule, compile, out var filter))
            {
                compiled.Add(new CompiledRule(rule, filter!));
            }
        }

        compiled.Sort(static (left, right) => right.Rule.Priority.CompareTo(left.Rule.Priority));
        _rules = [.. compiled];
    }

    /// <summary>成功加载的规则数量。</summary>
    public int RuleCount => _rules.Length;

    /// <summary>成功加载的规则（按优先级降序）。</summary>
    public IReadOnlyList<ColorRule> Rules
    {
        get
        {
            var list = new List<ColorRule>(_rules.Length);
            foreach (var item in _rules)
            {
                list.Add(item.Rule);
            }

            return list;
        }
    }

    /// <summary>解析包颜色：返回首条命中规则的颜色；无命中返回 <c>null</c>。</summary>
    public PacketColor? Resolve(in FilterEvalContext context)
    {
        foreach (var item in _rules)
        {
            if (item.Filter.Matches(in context))
            {
                return new PacketColor(item.Rule.Background, item.Rule.Foreground, item.Rule.Id.ToString());
            }
        }

        return null;
    }

    private bool TryCompile(ColorRule rule, Func<string, ICompiledFilter?> compile, out ICompiledFilter? filter)
    {
        filter = null;
        if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.FilterExpression))
        {
            return false;
        }

        try
        {
            filter = compile(rule.FilterExpression);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFailure(rule, ex.Message, ex);
            return false;
        }

        if (filter is null)
        {
            LogFailure(rule, "过滤器编译失败", null);
            return false;
        }

        return true;
    }

    private void LogFailure(ColorRule rule, string reason, Exception? ex) =>
        _log.Write(new LogEntry(
            DateTimeOffset.UtcNow,
            LogLevel.Error,
            Category,
            LogEvents.ClassificationRuleLoadFailed,
            $"着色规则「{rule.Name}」加载失败：{reason}",
            ex));

    private readonly record struct CompiledRule(ColorRule Rule, ICompiledFilter Filter);
}
