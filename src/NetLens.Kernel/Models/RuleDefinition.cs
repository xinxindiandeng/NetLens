namespace NetLens.Kernel.Models;

/// <summary>规则定义（不可变；由规则存储持久化并按优先级排序）。</summary>
public sealed record RuleDefinition
{
    /// <summary>规则 ID（<see cref="Guid.Empty"/> 表示尚未分配，保存时由服务分配）。</summary>
    public Guid Id { get; init; }

    /// <summary>规则名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>是否启用。</summary>
    public bool Enabled { get; init; }

    /// <summary>优先级（数值越大越先评估）。</summary>
    public int Priority { get; init; }

    /// <summary>作用平面。</summary>
    public RuleScope Scope { get; init; } = RuleScope.AppPlane;

    /// <summary>生效阶段。</summary>
    public RulePhase Phase { get; init; } = RulePhase.Request;

    /// <summary>匹配条件。</summary>
    public RuleCondition Condition { get; init; } = new();

    /// <summary>命中的动作列表。</summary>
    public IReadOnlyList<ActionDescriptor> Actions { get; init; } = [];

    /// <summary>命中后是否继续评估后续规则。</summary>
    public bool ContinueAfterMatch { get; init; } = true;

    /// <summary>标签。</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}
