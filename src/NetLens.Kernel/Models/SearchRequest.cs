namespace NetLens.Kernel.Models;

using NetLens.Kernel.Contracts;

/// <summary>包级搜索请求参数（负载/整包字节/字段精确匹配，可选协议限定与显示过滤器预过滤）。</summary>
public sealed record SearchRequest
{
    /// <summary>目标会话 ID。</summary>
    public long SessionId { get; init; }

    /// <summary>搜索文本（<see cref="SearchMode.HexBytes"/> 时为十六进制串；<see cref="SearchMode.ExactField"/> 时为字段值）。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>匹配模式。</summary>
    public SearchMode Mode { get; init; } = SearchMode.Substring;

    /// <summary>是否区分大小写（<see cref="SearchMode.HexBytes"/> 忽略）。</summary>
    public bool CaseSensitive { get; init; }

    /// <summary>搜索范围。</summary>
    public SearchScope Scope { get; init; } = SearchScope.Payload;

    /// <summary>限定协议名（如 <c>http</c>、<c>dns</c>、<c>tcp</c>；为空表示不限）。</summary>
    public IReadOnlyList<string>? Protocols { get; init; }

    /// <summary>可选显示过滤器预过滤（先匹配过滤器再搜索）。</summary>
    public ICompiledFilter? PreFilter { get; init; }

    /// <summary><see cref="SearchMode.ExactField"/> 模式下限定的字段名（如 <c>http.host</c>；为空匹配任意字段）。</summary>
    public string? Field { get; init; }

    /// <summary>最大命中数（默认 10000）。</summary>
    public int MaxResults { get; init; } = 10000;

    /// <summary>片段前后保留的上下文字节数（默认 48）。</summary>
    public int ContextBytes { get; init; } = 48;
}
