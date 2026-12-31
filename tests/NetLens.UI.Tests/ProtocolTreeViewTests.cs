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

    [Fact]
    public void Flatten_CarriesFieldAndExpertDto_ForStructuredRendering()
    {
        var field = new FieldDto("ip.version", "版本", 14, 1, FieldType.UInt8, "4", null);
        var expert = new ExpertDto("checksum.bad", "ip", ExpertSeverity.Warn, "校验和错误", null, 24, 2, null);
        var root = Node("ip", fields: [field], experts: [expert]);
        var expanded = Set(root);

        var rows = ProtocolTreeView.Flatten(root, expanded);

        Assert.Collection(
            rows,
            node => Assert.Equal(ProtocolTreeRowKind.Node, node.Kind),
            f =>
            {
                Assert.Equal(ProtocolTreeRowKind.Field, f.Kind);
                Assert.Same(field, f.Field);
                Assert.Null(f.Expert);
                Assert.Equal("ip.version = 4  （版本，UInt8，off=14 len=1）", f.Text);
            },
            e =>
            {
                Assert.Equal(ProtocolTreeRowKind.Expert, e.Kind);
                Assert.Same(expert, e.Expert);
                Assert.Null(e.Field);
                Assert.Equal("! [Warn] checksum.bad：校验和错误", e.Text);
            });
    }

    [Fact]
    public void Count_WalksWholeTree_IgnoringCollapseState()
    {
        var root = Node(
            "eth",
            fields: [new FieldDto("eth.type", "类型", 12, 2, FieldType.UInt16, "0x0800", null)],
            experts: [new ExpertDto("e1", "eth", ExpertSeverity.Note, "提示", null, null, null, null)],
            children:
            [
                Node(
                    "ip",
                    fields:
                    [
                        new FieldDto("ip.version", "版本", 14, 1, FieldType.UInt8, "4", null),
                        new FieldDto("ip.ttl", "生存时间", 22, 1, FieldType.UInt8, "64", null),
                    ],
                    children: [Node("tcp")]),
            ]);

        var counts = ProtocolTreeView.Count(root);

        Assert.Equal(3, counts.Nodes);
        Assert.Equal(3, counts.Fields);
        Assert.Equal(1, counts.Experts);
    }

    [Theory]
    [InlineData("eth", "link")]
    [InlineData("vlan", "link")]
    [InlineData("ip", "network")]
    [InlineData("IPv6", "network")]
    [InlineData("arp", "network")]
    [InlineData("tcp", "transport")]
    [InlineData("udp", "transport")]
    [InlineData("tls", "tls")]
    [InlineData("quic", "tls")]
    [InlineData("http", "app")]
    [InlineData("http2", "app")]
    [InlineData("dns", "app")]
    [InlineData("websocket", "app")]
    [InlineData("unknown-proto", "other")]
    public void LayerKey_MapsProtocolFilterNames_ToLayerGroups(string filterName, string expected)
    {
        Assert.Equal(expected, ProtocolTreeView.LayerKey(filterName));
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
        IReadOnlyList<ProtocolNodeDto>? children = null,
        IReadOnlyList<ExpertDto>? experts = null) =>
        new(ProtocolId.Unknown, filter, filter, 0, 0, "摘要", fields ?? [], children ?? [], experts ?? []);
}
