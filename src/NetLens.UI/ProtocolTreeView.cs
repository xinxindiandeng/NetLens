namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;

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
/// <param name="Text">该行纯文本（遵循「过滤名 = 值（中文名，类型，off=… len=…）」列格式，供复制与单测核对）。</param>
/// <param name="Depth">缩进层级（根为 0；字段 / 专家为其所属节点层级 + 1）。</param>
/// <param name="Node">节点行对应的 DTO；字段 / 专家行为空。</param>
/// <param name="HasChildren">是否为可折叠节点。</param>
/// <param name="Expanded">当前是否展开。</param>
/// <param name="Field">字段行对应的 DTO（v3.130 起结构化渲染用）；其余行为空。</param>
/// <param name="Expert">专家行对应的 DTO（v3.130 起结构化渲染用）；其余行为空。</param>
internal sealed record ProtocolTreeRow(
    ProtocolTreeRowKind Kind,
    string Text,
    int Depth,
    ProtocolNodeDto? Node,
    bool HasChildren,
    bool Expanded,
    FieldDto? Field = null,
    ExpertDto? Expert = null);

/// <summary>
/// 可折叠协议树：扁平行列表 + 逐节点展开/折叠（v3.130 起改为结构化渲染：
/// 协议节点行 = 矢量折叠箭头 + 按协议层级着色的过滤名徽标 + 标题 / 摘要 + 右侧 off/len 元信息；
/// 字段行 = 层级缩进导线 + 可选中文本（过滤名蓝、值加粗、中文说明与偏移弱化）；
/// 专家行 = 严重级着色底 + 严重级胶囊）。
/// 渲染逻辑与折叠逻辑分离，<see cref="Flatten"/> / <see cref="Count"/> / <see cref="LayerKey"/> 为纯函数便于单测。
/// </summary>
internal sealed class ProtocolTreeView : StackPanel
{
    /// <summary>每级缩进宽度（dp）：与 13px 的导线步距一致，窄坞下也不会把字段文本挤到右边。</summary>
    private const double IndentStep = 13;

    /// <summary>折叠箭头槽宽（dp）：无子节点的行也用同宽槽位，保证同级节点标题起始位置对齐。</summary>
    private const double Gutter = 14;

    /// <summary>字段 / 专家行文本起点相对节点行首的偏移：Gutter（箭头槽 14）+ 列间距 6 + 内边距差 1，使字段文本与节点徽标左对齐。</summary>
    private const double RowTextOffset = 21;

    private readonly HashSet<ProtocolNodeDto> _expanded = new(ReferenceEqualityComparer.Instance);
    private ProtocolNodeDto? _root;

    /// <summary>构造树视图（默认无内容）。</summary>
    public ProtocolTreeView()
    {
        Orientation = Orientation.Vertical;
        Spacing = 1;
        IsVisible = false;
    }

    /// <summary>是否有可显示的协议树。</summary>
    public bool HasTree => _root is not null;

    /// <summary>装载包详情：默认展开根与第一层（传输层），其余折叠。</summary>
    /// <param name="detail">包详情 DTO。</param>
    public void Show(PacketDetailDto detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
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
                    FieldText(field),
                    depth + 1,
                    null,
                    false,
                    false,
                    Field: field));
            }

            foreach (var expert in node.Experts)
            {
                rows.Add(new ProtocolTreeRow(
                    ProtocolTreeRowKind.Expert,
                    ExpertText(expert),
                    depth + 1,
                    null,
                    false,
                    false,
                    Expert: expert));
            }

            foreach (var child in node.Children)
            {
                Walk(child, depth + 1);
            }
        }
    }

    /// <summary>统计整棵协议树（不受折叠状态影响）：协议节点数 / 字段数 / 专家数，供树头部信息条显示。</summary>
    /// <param name="root">根节点。</param>
    /// <returns>(节点数, 字段数, 专家数)。</returns>
    public static (int Nodes, int Fields, int Experts) Count(ProtocolNodeDto root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var nodes = 0;
        var fields = 0;
        var experts = 0;
        Walk(root);
        return (nodes, fields, experts);

        void Walk(ProtocolNodeDto node)
        {
            nodes++;
            fields += node.Fields.Count;
            experts += node.Experts.Count;
            foreach (var child in node.Children)
            {
                Walk(child);
            }
        }
    }

    /// <summary>协议过滤名 → 语义层级键（徽标配色用）：link（链路）/ network（网络）/ transport（传输）/ tls（安全）/ app（应用）/ other。</summary>
    /// <param name="filterName">协议节点的 FilterName（如 <c>eth</c> / <c>ip</c> / <c>tcp</c> / <c>tls</c> / <c>http</c>）。</param>
    /// <returns>层级键。</returns>
    public static string LayerKey(string filterName) => filterName.ToLowerInvariant() switch
    {
        "eth" or "ethernet" or "vlan" or "sll" or "null" => "link",
        "ip" or "ipv4" or "ipv6" or "arp" or "icmp" or "icmpv6" => "network",
        "tcp" or "udp" => "transport",
        "tls" or "quic" => "tls",
        "http" or "http2" or "http3" or "dns" or "websocket" or "ssh" or "stun" or "turn" => "app",
        _ => "other",
    };

    /// <summary>节点行纯文本（旧列格式，保留给复制与日志对照）。</summary>
    private static string NodeText(ProtocolNodeDto node) =>
        $"[{node.FilterName}] {node.DisplayName}  off={node.Offset} len={node.Length}  {node.Summary}";

    /// <summary>字段行纯文本（与结构化渲染的 Inline 内容一致，复制出来是同一串）。</summary>
    private static string FieldText(FieldDto field) =>
        $"{field.FilterName} = {field.DisplayValue}  （{field.DisplayName}，{field.Type}，off={field.Offset} len={field.Length}）";

    /// <summary>专家行纯文本。</summary>
    private static string ExpertText(ExpertDto expert) =>
        $"! [{expert.Severity}] {expert.Id}：{expert.Summary}";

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

    private Border BuildRow(ProtocolTreeRow row) => row.Kind switch
    {
        ProtocolTreeRowKind.Node => BuildNodeRow(row),
        ProtocolTreeRowKind.Field => BuildFieldRow(row),
        _ => BuildExpertRow(row),
    };

    /// <summary>协议节点行：整行可点击折叠；悬停给中性底色，箭头按展开态旋转 90°。</summary>
    private Border BuildNodeRow(ProtocolTreeRow row)
    {
        var palette = Ui.P;
        var node = row.Node!;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto"),
            ColumnSpacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        grid.Children.Add(BuildGutter(row.Depth, (row.Depth * IndentStep) + Gutter, palette));

        var caret = BuildCaret(row.HasChildren, row.Expanded, palette);
        Grid.SetColumn(caret, 1);
        grid.Children.Add(caret);

        var badge = BuildBadge(node.FilterName, palette);
        Grid.SetColumn(badge, 2);
        grid.Children.Add(badge);

        var title = new TextBlock
        {
            FontSize = 11.5,
            Foreground = palette.Text,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var titleInlines = new InlineCollection
        {
            new Run(node.DisplayName) { FontWeight = FontWeight.SemiBold, Foreground = palette.Text },
        };
        if (!string.IsNullOrWhiteSpace(node.Summary))
        {
            titleInlines.Add(new Run("  " + node.Summary) { FontSize = 10.5, Foreground = palette.Muted });
        }

        title.Inlines = titleInlines;
        Grid.SetColumn(title, 3);
        grid.Children.Add(title);

        var meta = Ui.Text($"off {node.Offset} · len {node.Length}", 9.5, palette.Muted, mono: true);
        meta.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(meta, 4);
        grid.Children.Add(meta);

        var host = new Border
        {
            Child = grid,
            Background = palette.Transparent,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2, 3, 5, 3),
            Margin = new Thickness(0, 1, 0, 0),
        };
        if (!row.HasChildren)
        {
            return host;
        }

        host.Cursor = new Cursor(StandardCursorType.Hand);
        host.PointerEntered += (_, _) => host.Background = palette.Hover;
        host.PointerExited += (_, _) => host.Background = palette.Transparent;
        host.PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(host).Properties.IsLeftButtonPressed)
            {
                return;
            }

            Toggle(node);
            e.Handled = true;
        };
        return host;
    }

    /// <summary>字段行：可选中文本（过滤名 AccentText 加粗 / 「 = 」弱化 / 值加粗 / 中文说明与偏移小号弱化），带悬停底色。</summary>
    private static Border BuildFieldRow(ProtocolTreeRow row)
    {
        var palette = Ui.P;
        var field = row.Field!;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        grid.Children.Add(BuildGutter(row.Depth, (row.Depth * IndentStep) + RowTextOffset, palette));

        var text = new SelectableTextBlock
        {
            FontFamily = Ui.MonoFont,
            FontSize = 10.5,
            Foreground = palette.Text,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.Inlines = new InlineCollection
        {
            new Run(field.FilterName) { FontWeight = FontWeight.SemiBold, Foreground = palette.AccentText },
            new Run(" = ") { Foreground = palette.Muted },
            new Run(field.DisplayValue) { FontWeight = FontWeight.SemiBold, Foreground = palette.Text },
            new Run($"  （{field.DisplayName}，{field.Type}，off={field.Offset} len={field.Length}）")
            {
                FontSize = 9.5,
                Foreground = palette.Muted,
            },
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var host = new Border
        {
            Child = grid,
            Background = palette.Transparent,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2, 2, 6, 2),
        };
        host.PointerEntered += (_, _) => host.Background = palette.Hover;
        host.PointerExited += (_, _) => host.Background = palette.Transparent;
        return host;
    }

    /// <summary>专家行：按严重级整体着色（底色低饱和 tint + 严重级胶囊 + 同色系文字），说明文本可选中。</summary>
    private static Border BuildExpertRow(ProtocolTreeRow row)
    {
        var palette = Ui.P;
        var expert = row.Expert!;
        var (label, bg, fg) = ExpertStyle(expert.Severity, palette);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"),
            ColumnSpacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        grid.Children.Add(BuildGutter(row.Depth, (row.Depth * IndentStep) + RowTextOffset, palette));

        var pill = new Border
        {
            Background = palette.Surface,
            CornerRadius = new CornerRadius(4),
            Height = 16,
            Padding = new Thickness(5, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = label,
                FontSize = 9,
                FontWeight = FontWeight.SemiBold,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(pill, 1);
        grid.Children.Add(pill);

        var text = new SelectableTextBlock
        {
            FontFamily = Ui.MonoFont,
            FontSize = 10,
            Foreground = fg,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.Inlines = new InlineCollection
        {
            new Run(expert.Id + "：") { FontWeight = FontWeight.SemiBold },
            new Run(expert.Summary),
        };
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);

        return new Border
        {
            Child = grid,
            Background = bg,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2, 3, 6, 3),
            Margin = new Thickness(0, 1, 0, 1),
        };
    }

    /// <summary>缩进导线槽：按层级画 1px 竖线，让深层字段的归属协议一眼可辨。</summary>
    /// <param name="depth">缩进层级。</param>
    /// <param name="width">槽位总宽（节点行 = 层级缩进 + 箭头槽；字段 / 专家行 = 层级缩进 + 文本偏移）。</param>
    /// <param name="palette">当前调色板。</param>
    private static Grid BuildGutter(int depth, double width, UiPalette palette)
    {
        var gutter = new Grid
        {
            Width = width,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        for (var level = 0; level < depth; level++)
        {
            gutter.Children.Add(new Border
            {
                Width = 1,
                Background = palette.Divider,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness((level * IndentStep) + 6, 0, 0, 0),
            });
        }

        return gutter;
    }

    /// <summary>折叠箭头槽：有子节点画矢量箭头（展开旋转 90°），叶子节点画 4px 圆点占位。</summary>
    private static Border BuildCaret(bool hasChildren, bool expanded, UiPalette palette)
    {
        if (!hasChildren)
        {
            return new Border
            {
                Width = Gutter,
                Height = Gutter,
                Child = new Border
                {
                    Width = 4,
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = palette.Border,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        var chevron = Ui.Icon("chevron", 10, palette.Muted);
        chevron.RenderTransformOrigin = RelativePoint.Center;
        chevron.RenderTransform = new RotateTransform(expanded ? 90 : 0);
        return new Border
        {
            Width = Gutter,
            Height = Gutter,
            Child = chevron,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }

    /// <summary>协议过滤名徽标：按层级取色（链路灰蓝 / 网络蓝 / 传输琥珀 / 安全紫 / 应用绿）的等宽小胶囊。</summary>
    private static Border BuildBadge(string filterName, UiPalette palette)
    {
        var (bg, fg) = LayerBrushes(LayerKey(filterName), palette);
        return new Border
        {
            Background = bg,
            CornerRadius = new CornerRadius(4),
            Height = 16,
            Padding = new Thickness(5, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = filterName,
                FontSize = 9,
                FontFamily = Ui.MonoFont,
                FontWeight = FontWeight.SemiBold,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
            },
        };
    }

    /// <summary>层级键 → 徽标配色（全部取主题标签令牌，亮 / 暗两套自动适配）。</summary>
    private static (IBrush Bg, IBrush Fg) LayerBrushes(string key, UiPalette palette) => key switch
    {
        "network" => (palette.TagBlueBg, palette.TagBlueFg),
        "transport" => (palette.TagAmberBg, palette.TagAmberFg),
        "tls" => (palette.TagPurpleBg, palette.TagPurpleFg),
        "app" => (palette.TagGreenBg, palette.TagGreenFg),
        _ => (palette.TagSlateBg, palette.TagSlateFg),
    };

    /// <summary>专家严重级 → (中文标签, 行底色, 文字色)。</summary>
    private static (string Label, IBrush Bg, IBrush Fg) ExpertStyle(ExpertSeverity severity, UiPalette palette) => severity switch
    {
        ExpertSeverity.Error => ("错误", palette.BadBg, palette.BadFg),
        ExpertSeverity.Warn => ("警告", palette.InfBg, palette.InfFg),
        ExpertSeverity.Note => ("提示", palette.HiBg, palette.HiFg),
        _ => ("对话", palette.UnkBg, palette.UnkFg),
    };

    private void Toggle(ProtocolNodeDto node)
    {
        if (!_expanded.Remove(node))
        {
            _expanded.Add(node);
        }

        Rebuild();
    }
}
