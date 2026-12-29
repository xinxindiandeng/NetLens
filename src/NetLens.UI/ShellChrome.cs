namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>外壳尺寸常量（对齐原型 Windows 平台：<c>layout.css</c> / <c>capture.css</c> / <c>META.windows</c>）。</summary>
internal static class ShellMetrics
{
    /// <summary>图标轨宽度（64px）。</summary>
    public const double RailWidth = 64;

    /// <summary>合并顶栏高度（42px）。</summary>
    public const double TopBarHeight = 42;

    /// <summary>单行工具栏高度（38px）。</summary>
    public const double ToolbarHeight = 38;

    /// <summary>状态栏高度（28px）。</summary>
    public const double StatusHeight = 28;

    /// <summary>左侧选择列表宽度（228px）。</summary>
    public const double PickerWidth = 228;

    /// <summary>选择列表折叠后的细轨宽度（34px）。</summary>
    public const double PickerRailWidth = 34;

    /// <summary>右侧功能坞宽度（256px）。</summary>
    public const double DockWidth = 256;

    /// <summary>卡片圆角（8px）。</summary>
    public const double CardRadius = 8;

    /// <summary>控件圆角（4px）。</summary>
    public const double CtrlRadius = 4;

    /// <summary>胶囊圆角（6px）。</summary>
    public const double PillRadius = 6;
}

/// <summary>外壳通用控件工厂（纯视图，颜色取自 <see cref="UiTheme.Palette"/>）。</summary>
internal static class ShellUi
{
    /// <summary>构建 28×28 图标按钮（原型 <c>.icon-btn</c>；激活时主色浅底）。</summary>
    /// <param name="icon">图标名。</param>
    /// <param name="tip">悬停提示。</param>
    /// <param name="onClick">点击回调。</param>
    /// <param name="active">是否激活（主色浅底）。</param>
    /// <param name="size">图标边长（缺省 15）。</param>
    public static Border IconButton(string icon, string tip, Action onClick, bool active = false, double size = 15)
    {
        ArgumentNullException.ThrowIfNull(onClick);
        var palette = Ui.P;
        var button = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(ShellMetrics.CtrlRadius),
            Background = active ? palette.AccentSoft : palette.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Icon(icon, size, active ? palette.AccentText : palette.Text),
        };
        button.PointerEntered += (_, _) =>
        {
            if (!active)
            {
                button.Background = palette.Hover;
            }
        };
        button.PointerExited += (_, _) => button.Background = active ? palette.AccentSoft : palette.Transparent;
        button.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
            {
                onClick();
                e.Handled = true;
            }
        };
        ToolTip.SetTip(button, tip);
        return button;
    }

    /// <summary>构建胶囊标签（原型 <c>.tb-tag</c>）。</summary>
    /// <param name="text">文本。</param>
    /// <param name="warn">是否警告色（只读）。</param>
    public static Border Pill(string text, bool warn = false)
    {
        var palette = Ui.P;
        return new Border
        {
            Height = 18,
            Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(ShellMetrics.PillRadius),
            Background = warn ? palette.LateBg : palette.TagSlateBg,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Text(text, 9.5, warn ? palette.LateFg : palette.TagSlateFg, FontWeight.SemiBold),
        };
    }

    /// <summary>构建垂直分隔线（原型 <c>.tool-sep</c> / <c>.tb-sep</c>）。</summary>
    public static Border VSep(double height = 18, double marginX = 4) => new()
    {
        Width = 1,
        Height = height,
        Background = Ui.P.Divider,
        Margin = new Thickness(marginX, 0, marginX, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };
}

/// <summary>工具栏按钮（原型 <c>.tool</c>：图标 + 文案；主按钮主色底，激活项浅底主色字，禁用半透明）。</summary>
internal sealed class ShellToolButton
{
    private readonly Border _root;
    private readonly Control _icon;
    private readonly TextBlock _label;
    private readonly bool _primary;
    private bool _enabled = true;
    private bool _on;

    /// <summary>构造工具栏按钮。</summary>
    /// <param name="label">文案。</param>
    /// <param name="icon">图标名。</param>
    /// <param name="onClick">点击回调。</param>
    /// <param name="primary">是否主按钮。</param>
    /// <param name="on">是否激活态。</param>
    public ShellToolButton(string label, string icon, Action onClick, bool primary = false, bool on = false)
    {
        ArgumentNullException.ThrowIfNull(onClick);
        _primary = primary;
        _on = on;
        var palette = Ui.P;
        _label = Ui.Text(label, 11.5, primary ? palette.AccentFg : palette.Text, primary ? FontWeight.SemiBold : FontWeight.Normal);
        _icon = Ui.Icon(icon, 12, primary ? palette.AccentFg : palette.Text);
        var content = Ui.HStack(5);
        content.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(_icon);
        content.Children.Add(_label);
        _root = new Border
        {
            Height = 26,
            Padding = new Thickness(9, 0, 9, 0),
            CornerRadius = new CornerRadius(ShellMetrics.CtrlRadius),
            BorderThickness = new Thickness(1),
            BorderBrush = palette.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };
        _root.PointerEntered += (_, _) =>
        {
            if (_enabled && !_primary)
            {
                _root.Background = palette.Hover;
            }
        };
        _root.PointerExited += (_, _) => Apply();
        _root.PointerPressed += (_, e) =>
        {
            if (_enabled && e.GetCurrentPoint(_root).Properties.IsLeftButtonPressed)
            {
                onClick();
                e.Handled = true;
            }
        };
        Apply();
    }

    /// <summary>按钮根控件。</summary>
    public Border Root => _root;

    /// <summary>设置可用状态（禁用时半透明且不响应）。</summary>
    /// <param name="enabled">是否可用。</param>
    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled)
        {
            return;
        }

        _enabled = enabled;
        Apply();
    }

    /// <summary>设置激活态（主色浅底 + 主色文字）。</summary>
    /// <param name="on">是否激活。</param>
    public void SetOn(bool on)
    {
        if (_on == on)
        {
            return;
        }

        _on = on;
        Apply();
    }

    private void Apply()
    {
        var palette = Ui.P;
        _root.Opacity = _enabled ? 1 : 0.45;
        _root.Cursor = _enabled ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        if (_primary)
        {
            _root.Background = palette.Accent;
            _root.BorderBrush = palette.Transparent;
            return;
        }

        _root.Background = _on ? palette.AccentSoft : palette.Transparent;
        _root.BorderBrush = _on ? palette.Accent : palette.Transparent;
        _label.Foreground = _on ? palette.AccentText : palette.Text;
        _label.FontWeight = _on ? FontWeight.SemiBold : FontWeight.Normal;
    }
}
