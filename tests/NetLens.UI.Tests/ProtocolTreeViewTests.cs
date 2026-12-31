namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>协议树扁平化测试：折叠隐藏子树、展开按「字段 → 专家 → 子节点」输出、全折叠只留根。</summary>
public sealed class ProtocolTreeViewTests
{
    [Fact]
    public void Flatten_CollapsedNode_HidesFieldsAndChildren()
    {
        var root = Node("eth", children: [Node("ip", children: [Node("tcp")])]);
        var expanded = Set();

        var row = Assert.Single(ProtocolTreeView.Flatten(root, expanded));

        Assert.Equal(ProtocolTreeRowKind.Node, row.Kind);
        Assert.True(row.HasChildren);
        Assert.False(row.Expanded);
    }

    [Fact]
    public void Flatten_ExpandedNode_EmitsFieldThenChild()
    {
        var field = new FieldDto("http.host", "主机", 0, 4, FieldType.String, "a.com", null);
        var root = Node("http", fields: [field], children: [Node("tcp")]);
        var expanded = Set(root);

        var rows = ProtocolTreeView.Flatten(root, expanded);

        Assert.Collection(
            rows,
            r => Assert.Equal(ProtocolTreeRowKind.Node, r.Kind),
            r =>
            {
                Assert.Equal(ProtocolTreeRowKind.Field, r.Kind);
                Assert.Equal(1, r.Depth);
            },
            r =>
            {
                Assert.Equal(ProtocolTreeRowKind.Node, r.Kind);
                Assert.Equal(1, r.Depth);
                Assert.False(r.HasChildren);
            });
    }

    [Fact]
    public void Flatten_OnlyRootExpanded_StopsAtFirstLevel()
    {
        var root = Node("eth", children: [Node("ip", children: [Node("tcp")])]);

        var rows = ProtocolTreeView.Flatten(root, Set(root));

        Assert.Equal(2, rows.Count);
        Assert.Equal(["eth", "ip"], rows.Select(r => r.Node?.FilterName ?? string.Empty));
    }

    private static HashSet<ProtocolNodeDto> Set(params ProtocolNodeDto[] nodes)
    {
        var set = new HashSet<ProtocolNodeDto>(ReferenceEqualityComparer.Instance);
        foreach (var node in nodes)
        {
            set.Add(node);
        }

        return set;
    }

    private static ProtocolNodeDto Node(
        string filter,
        IReadOnlyList<FieldDto>? fields = null,
        IReadOnlyList<ProtocolNodeDto>? children = null) =>
        new(ProtocolId.Unknown, filter, filter, 0, 0, "摘要", fields ?? [], children ?? [], []);
}
