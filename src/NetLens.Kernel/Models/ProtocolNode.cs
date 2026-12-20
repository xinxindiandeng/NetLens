namespace NetLens.Kernel.Models;

/// <summary>协议树节点（解析器只填本层，子节点由管线挂接）。</summary>
public sealed class ProtocolNode
{
    /// <summary>构造协议节点。</summary>
    public ProtocolNode(
        ProtocolId id,
        string filterName,
        string displayName,
        int offset,
        int length,
        string summary = "",
        IReadOnlyList<FieldNode>? fields = null,
        IReadOnlyList<ProtocolNode>? children = null,
        IReadOnlyList<ExpertInfo>? experts = null)
    {
        Id = id;
        FilterName = filterName;
        DisplayName = displayName;
        Offset = offset;
        Length = length;
        Summary = summary;
        Fields = fields ?? Array.Empty<FieldNode>();
        Children = children ?? Array.Empty<ProtocolNode>();
        Experts = experts ?? Array.Empty<ExpertInfo>();
    }

    /// <summary>协议。</summary>
    public ProtocolId Id { get; }

    /// <summary>显示过滤器前缀（如 <c>ip</c>、<c>tcp</c>）。</summary>
    public string FilterName { get; }

    /// <summary>显示名称。</summary>
    public string DisplayName { get; }

    /// <summary>在包内的绝对偏移。</summary>
    public int Offset { get; }

    /// <summary>字节长度。</summary>
    public int Length { get; }

    /// <summary>单行摘要。</summary>
    public string Summary { get; }

    /// <summary>本层字段。</summary>
    public IReadOnlyList<FieldNode> Fields { get; }

    /// <summary>子协议节点。</summary>
    public IReadOnlyList<ProtocolNode> Children { get; }

    /// <summary>本层专家信息。</summary>
    public IReadOnlyList<ExpertInfo> Experts { get; }

    /// <summary>按显示名查找首个字段。</summary>
    public FieldNode? Field(string filterName)
    {
        foreach (var field in Fields)
        {
            if (string.Equals(field.FilterName, filterName, StringComparison.OrdinalIgnoreCase))
            {
                return field;
            }
        }

        return null;
    }

    /// <summary>返回挂接了子节点的新节点（管线逐层解析时使用，原节点保持不变）。</summary>
    public ProtocolNode WithChildren(IReadOnlyList<ProtocolNode> children) =>
        new(Id, FilterName, DisplayName, Offset, Length, Summary, Fields, children, Experts);

    /// <summary>返回追加专家信息的新节点。</summary>
    public ProtocolNode WithExperts(IReadOnlyList<ExpertInfo> experts) =>
        new(Id, FilterName, DisplayName, Offset, Length, Summary, Fields, Children, experts);

    /// <summary>深度优先查找指定显示名前缀的节点。</summary>
    public ProtocolNode? Find(string filterName)
    {
        foreach (var node in Walk())
        {
            if (string.Equals(node.FilterName, filterName, StringComparison.OrdinalIgnoreCase))
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>深度优先遍历（含自身）。</summary>
    public IEnumerable<ProtocolNode> Walk()
    {
        yield return this;
        foreach (var child in Children)
        {
            foreach (var descendant in child.Walk())
            {
                yield return descendant;
            }
        }
    }
}
