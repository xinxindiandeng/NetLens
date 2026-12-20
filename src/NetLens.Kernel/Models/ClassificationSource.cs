namespace NetLens.Kernel.Models;

/// <summary>分类结果来源。</summary>
public enum ClassificationSource
{
    /// <summary>内置启发式分类器。</summary>
    Heuristic,

    /// <summary>声明式规则。</summary>
    Rule,

    /// <summary>AI 分类器。</summary>
    Ai,

    /// <summary>用户手动覆盖。</summary>
    User,
}
