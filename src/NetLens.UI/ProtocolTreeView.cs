namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NetLens.Application.Dto;

/// <summary>协议树行类型：协议节点 / 字段 / 专家信息。</summary>
internal enum ProtocolTreeRowKind
{
    /// <summary>协议节点（可折叠）。</summary>
    Node,
    /// <summary>节点字段。</summary>
    Field,
    /// <summary>节点专家信息。</summary>
    Expert,
}

/// <summary>扁平化后的协议树行（可折叠树按可见行渲染，避免嵌套控件逐层重建）。</summary>
/// <param name="Kind">行类型。</param>
/// <param name="Text">该行渲染文本（沿用详情文本的列格式）。</param>
/// <param name="Depth">缩进层级（根为 0）。</param>
/// <param name="Node">节点行对应的 DTO；字段/专家行为空。</param>
/// <param name="HasChildren">是否为可折叠节点。</param>
/// <param name="Expanded">当前是否展开。</param>
internal sealed record ProtocolTreeRow(
    ProtocolTreeRowKind Kind,
    string Text,
    int Depth,
    ProtocolNodeDto? Node,
    bool HasChildren,
    bool Expanded);

/// <summary>
/// 可折叠协议树：扁平行列表 + 逐节点展开/折叠（保留文本选中与复制），
/// 并提供「全展开 / 全折叠」。渲染逻辑与折叠逻辑分离，<see cref="Flatten"/> 为纯函数便于单测。
/// </summary>
internal sealed class ProtocolTreeView : StackPanel
{
    private readonly HashSet<ProtocolNodeDto> _expanded = new(ReferenceEqualityComparer.Instance);
    private ProtocolNodeDto? _root;

    /// <summary>构造树视图（默认无内容）。</summary>
    public ProtocolTreeView()
    {
        Orientation = Avalonia.Layout.Orientation.Vertical;
        IsVisible = false;
    }

    /// <summary>是否有可显示的协议树。</summary>
    public bool HasTree => _root is not null;

    /// <summary>装载包详情：默认展开根与第一层（传输层），其余折叠。</summary>
    /// <param name="detail">包详情 DTO。</param>
    public void Show(PacketDetailDto detail)
    {
        _root = detail.Root;
        _expanded.Clear();
        if (_root is not null)
        {
            _expanded.Add(_root);
            foreach (var child in _root.Children)
            {
                _expanded.Add(child);
            }
        }

        Rebuild();
    }

    /// <summary>清空树（回到无内容状态）。</summary>
    public void Clear()
    {
        _root = null;
        _expanded.Clear();
        Children.Clear();
    }

    /// <summary>展开全部节点。</summary>
    public void ExpandAll()
    {
        if (_root is not null)
        {
            AddAll(_root);
            Rebuild();
        }

        void AddAll(ProtocolNodeDto node)
        {
            _expanded.Add(node);
            foreach (var child in node.Children)
            {
                AddAll(child);
            }
        }
    }

    /// <summary>折叠全部节点（根保持展开，便于继续下钻）。</summary>
    public void CollapseAll()
    {
        if (_root is not null)
        {
            _expanded.Clear();
            _expanded.Add(_root);
            Rebuild();
        }
    }

    /// <summary>把协议树按当前折叠状态扁平化为可见行。</summary>
    /// <param name="root">根节点。</param>
    /// <param name="expanded">已展开节点集合（引用相等）。</param>
    /// <returns>从上到下的可见行。</returns>
    public static IReadOnlyList<ProtocolTreeRow> Flatten(ProtocolNodeDto root, ISet<ProtocolNodeDto> expanded)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(expanded);
        var rows = new List<ProtocolTreeRow>(16);
        Walk(root, 0);
        return rows;

        void Walk(ProtocolNodeDto node, int depth)
        {
            var hasChildren = node.Children.Count > 0;
            var open = !hasChildren || expanded.Contains(node);
            rows.Add(new ProtocolTreeRow(ProtocolTreeRowKind.Node, NodeText(node), depth, node, hasChildren, open));
            if (!open)
            {
                return;
            }

            foreach (var field in node.Fields)
            {
                rows.Add(new ProtocolTreeRow(
                    ProtocolTreeRowKind.Field,
                    $"{field.FilterName} = {field.DisplayValue}  （{field.DisplayName}，{field.Type}，off={field.Offset} len={field.Length}）",
                    depth + 1,
                    null,
                    false,
                    false));
            }

            foreach (var expert in node.Experts)
            {
                rows.Add(new ProtocolTreeRow(
                    ProtocolTreeRowKind.Expert,
                    $"! [{expert.Severity}] {expert.Id}：{expert.Summary}",
                    depth + 1,
                    null,
                    false,
                    false));
            }

            foreach (var child in node.Children)
            {
                Walk(child, depth + 1);
            }
        }
    }

    private static string NodeText(ProtocolNodeDto node) =>
        $"[{node.FilterName}] {node.DisplayName}  off={node.Offset} len={node.Length}  {node.Summary}";

    private void Rebuild()
    {
        Children.Clear();
        if (_root is null)
        {
            return;
        }

        foreach (var row in Flatten(_root, _expanded))
        {
            Children.Add(BuildRow(row));
        }
    }

    private Grid BuildRow(ProtocolTreeRow row)
    {
        var palette = Ui.P;
        var line = new SelectableTextBlock
        {
            Text = row.Text,
            FontFamily = Ui.MonoFont,
            FontSize = 11,
            Foreground = row.Kind == ProtocolTreeRowKind.Expert ? palette.Muted : palette.Text,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(row.Depth * 12, 0, 0, 0),
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("14,*") };
        if (row.HasChildren && row.Node is { } node)
        {
            grid.Children.Add(Ui.Clickable(
                Ui.Text(row.Expanded ? "▾" : "▸", 10, palette.Muted, mono: true),
                () => Toggle(node),
                radius: 3,
                padding: new Thickness(2, 0, 0, 0)));
        }

        Grid.SetColumn(line, 1);
        grid.Children.Add(line);
        return grid;
    }

    private void Toggle(ProtocolNodeDto node)
    {
        if (!_expanded.Remove(node))
        {
            _expanded.Add(node);
        }

        Rebuild();
    }
}
