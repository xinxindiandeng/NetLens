namespace NetLens.Kernel.Contracts;

/// <summary>编译后的显示过滤谓词（线程安全、无状态，可在查询/导出/UI 复用）。</summary>
public interface ICompiledFilter
{
    /// <summary>原始表达式文本。</summary>
    string Expression { get; }

    /// <summary>表达式引用的字段名集合（用于字段高亮/依赖分析）。</summary>
    IReadOnlySet<string> ReferencedFields { get; }

    /// <summary>判断包是否匹配。</summary>
    bool Matches(in FilterEvalContext ctx);
}
