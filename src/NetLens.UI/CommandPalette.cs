namespace NetLens.UI;

using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>命令面板条目（原型 <c>cmdkCommands</c>：分组 / id / 标题 / 说明 / 图标 / 关键字 / 动作）。</summary>
/// <param name="Group">分组名（跳转页面 / 打开面板 / 常用动作）。</param>
/// <param name="Id">唯一 id（最近使用按 id 记录）。</param>
/// <param name="Label">标题。</param>
/// <param name="Hint">说明。</param>
/// <param name="Icon">图标名。</param>
/// <param name="Keywords">检索关键字（英文别名）。</param>
/// <param name="Invoke">执行动作。</param>
internal sealed record PaletteCommand(string Group, string Id, string Label, string Hint, string Icon, string Keywords, Action Invoke);

/// <summary>
/// 命令面板（原型 <c>renderCmdk</c> §29.14）：Ctrl+K 打开的浮层，统一入口跳转页面 / 打开面板 / 执行常用动作；
/// ↑↓ 选择、Enter 执行、Esc 关闭；空查询时把最近使用（最多 5 条，跨刷新保留）置顶，非空查询按相关度排序。
/// </summary>
internal sealed class CommandPalette
{
    private const int RecentLimit = 5;
    private readonly IReadOnlyList<PaletteCommand> _commands;
    private readonly Action<PaletteCommand> _run;
    private readonly string _recentPath;
    private readonly List<string> _recent;
    private readonly Border _panel;
    private readonly TextBox _query;
    private readonly StackPanel _list;
    private readonly TextBlock _count;
    private List<PaletteCommand> _filtered = [];
    private int _index;

    /// <summary>构造命令面板。</summary>
    /// <param name="commands">全部命令。</param>
    /// <param name="run">执行回调（负责关闭面板并运行命令）。</param>
    /// <param name="recentPath">最近使用记录文件（缺省 <c>%LOCALAPPDATA%/NetLens/ui-cmd-recent.json</c>）。</param>
    public CommandPalette(IReadOnlyList<PaletteCommand> commands, Action<PaletteCommand> run, string? recentPath = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(run);
        _commands = commands;
        _run = run;
        _recentPath = recentPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetLens",
            "ui-cmd-recent.json");
        _recent = LoadRecent(_recentPath);
        var palette = Ui.P;

        _query = new TextBox
        {
            FontSize = 13,
            Background = palette.Transparent,
            Foreground = palette.Text,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinHeight = 0,
            VerticalContentAlignment = VerticalAlignment.Center,
            PlaceholderText = "搜索页面、面板或动作…（例如：进程 / 过滤 / 主题）",
            AcceptsReturn = false,
        };
        _query.TextChanged += (_, _) =>
        {
            _index = 0;
            Refresh();
        };
        _query.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Up or Key.Enter or Key.Escape)
            {
                HandleKey(e);
            }
        };

        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Height = 42,
            Margin = new Thickness(12, 0, 12, 0),
        };
        var headIcon = Ui.Icon("search", 15, palette.Muted);
        var esc = Kbd("Esc");
        Grid.SetColumn(headIcon, 0);
        Grid.SetColumn(_query, 1);
        Grid.SetColumn(esc, 2);
        head.Children.Add(headIcon);
        head.Children.Add(_query);
        head.Children.Add(esc);

        _list = new StackPanel { Spacing = 1, Margin = new Thickness(6, 4, 6, 4) };
        var scroll = new ScrollViewer
        {
            Content = _list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 320,
        };

        _count = Ui.Text("0 项", 10, palette.Muted);
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        var foot = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(12, 0, 12, 0),
            Height = 32,
        };
        var hints = Ui.HStack(10);
        hints.Children.Add(Ui.Text("↑↓ 选择 · Enter 执行 · Ctrl+K 开关", 10, palette.Muted));
        Grid.SetColumn(hints, 0);
        Grid.SetColumn(_count, 1);
        foot.Children.Add(hints);
        foot.Children.Add(_count);

        _panel = new Border
        {
            Width = 580,
            CornerRadius = new CornerRadius(10),
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 96, 0, 0),
            ClipToBounds = true,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 10, Color = Color.FromArgb(0x38, 0, 0, 0) }),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                Children =
                {
                    head,
                    scroll,
                    foot,
                },
            },
        };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(foot, 2);
        var headRule = new Border { Height = 1, Background = palette.Divider, VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetRow(headRule, 0);
        ((Grid)_panel.Child!).Children.Add(headRule);
        var footRule = new Border { Height = 1, Background = palette.Divider, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetRow(footRule, 2);
        ((Grid)_panel.Child!).Children.Add(footRule);

        var mask = new Border { Background = palette.Overlay };
        mask.PointerPressed += (_, _) => Close();
        var host = new Grid();
        host.Children.Add(mask);
        host.Children.Add(_panel);
        Root = host;
        Root.IsVisible = false;
    }

    /// <summary>浮层根控件（覆盖整个窗口；关闭时不可见）。</summary>
    public Grid Root { get; }

    /// <summary>是否打开。</summary>
    public bool IsOpen { get; private set; }

    /// <summary>打开 / 关闭状态变化（供外壳刷新搜索按钮激活态）。</summary>
    public event Action? OpenChanged;

    /// <summary>打开面板并聚焦搜索框。</summary>
    public void Open()
    {
        if (IsOpen)
        {
            return;
        }

        IsOpen = true;
        Root.IsVisible = true;
        _index = 0;
        _query.Text = string.Empty;
        Refresh();
        OpenChanged?.Invoke();
        _query.Focus();
    }

    /// <summary>关闭面板。</summary>
    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        Root.IsVisible = false;
        OpenChanged?.Invoke();
    }

    /// <summary>处理面板键盘事件（↑↓ 选择 / Enter 执行 / Esc 关闭）；返回是否已处理。</summary>
    /// <param name="e">键盘事件参数。</param>
    public bool HandleKey(KeyEventArgs e)
    {
        if (!IsOpen)
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                return true;
            case Key.Down:
                if (_filtered.Count > 0)
                {
                    _index = (_index + 1) % _filtered.Count;
                    RenderList();
                }

                e.Handled = true;
                return true;
            case Key.Up:
                if (_filtered.Count > 0)
                {
                    _index = (_index - 1 + _filtered.Count) % _filtered.Count;
                    RenderList();
                }

                e.Handled = true;
                return true;
            case Key.Enter:
                if (_index >= 0 && _index < _filtered.Count)
                {
                    var command = _filtered[_index];
                    Run(command);
                }

                e.Handled = true;
                return true;
            default:
                return false;
        }
    }

    private void Run(PaletteCommand command)
    {
        Remember(command.Id);
        Close();
        _run(command);
    }

    private void Remember(string id)
    {
        _recent.Remove(id);
        _recent.Insert(0, id);
        while (_recent.Count > RecentLimit)
        {
            _recent.RemoveAt(_recent.Count - 1);
        }

        try
        {
            var dir = Path.GetDirectoryName(_recentPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_recentPath, JsonSerializer.Serialize(_recent));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 最近使用落盘失败不影响本次运行。
        }
    }

    private static List<string> LoadRecent(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    private void Refresh()
    {
        var q = (_query.Text ?? string.Empty).Trim().ToLowerInvariant();
        if (q.Length > 0)
        {
            _filtered = _commands
                .Select((command, order) => (Command: command, Order: order, Score: Score(command, q)))
                .Where(entry => entry.Score < 3)
                .OrderBy(entry => entry.Score)
                .ThenBy(entry => entry.Order)
                .Select(entry => entry.Command)
                .ToList();
        }
        else
        {
            var recent = _recent
                .Select(id => _commands.FirstOrDefault(command => command.Id == id))
                .Where(command => command is not null)
                .Select(command => command! with { Group = "最近使用" })
                .ToList();
            var seen = recent.Select(command => command.Id).ToHashSet(StringComparer.Ordinal);
            _filtered = [.. recent, .. _commands.Where(command => !seen.Contains(command.Id))];
        }

        if (_index >= _filtered.Count)
        {
            _index = Math.Max(0, _filtered.Count - 1);
        }

        RenderList();
    }

    private static int Score(PaletteCommand command, string q)
    {
        var label = command.Label.ToLowerInvariant();
        if (label.StartsWith(q, StringComparison.Ordinal))
        {
            return 0;
        }

        if (label.Contains(q, StringComparison.Ordinal))
        {
            return 1;
        }

        if (command.Keywords.Contains(q, StringComparison.Ordinal))
        {
            return 2;
        }

        var haystack = $"{command.Label} {command.Hint} {command.Keywords}".ToLowerInvariant();
        return haystack.Contains(q, StringComparison.Ordinal) ? 2 : 3;
    }

    private void RenderList()
    {
        var palette = Ui.P;
        _list.Children.Clear();
        _count.Text = $"{_filtered.Count} 项";
        if (_filtered.Count == 0)
        {
            var empty = new StackPanel { Spacing = 6, Margin = new Thickness(0, 22, 0, 22), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(Ui.Icon("search", 22, palette.Muted));
            var text = Ui.Text($"没有匹配「{(_query.Text ?? string.Empty).Trim()}」的命令", 11.5, palette.Muted);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(text);
            _list.Children.Add(empty);
            return;
        }

        string? lastGroup = null;
        for (var i = 0; i < _filtered.Count; i++)
        {
            var command = _filtered[i];
            if (!string.Equals(command.Group, lastGroup, StringComparison.Ordinal))
            {
                lastGroup = command.Group;
                var cap = Ui.Text(command.Group, 10, palette.Muted, FontWeight.SemiBold);
                cap.Margin = new Thickness(8, 8, 8, 3);
                _list.Children.Add(cap);
            }

            var index = i;
            var on = i == _index;
            var label = Ui.Text(command.Label, 12, on ? palette.AccentText : palette.Text, on ? FontWeight.SemiBold : FontWeight.Normal);
            var hint = Ui.Text(command.Hint, 10.5, palette.Muted, ellipsis: true);
            hint.Margin = new Thickness(8, 0, 0, 0);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 8 };
            var icon = Ui.Icon(command.Icon, 14, on ? palette.AccentText : palette.Text);
            Grid.SetColumn(icon, 0);
            Grid.SetColumn(label, 1);
            Grid.SetColumn(hint, 2);
            row.Children.Add(icon);
            row.Children.Add(label);
            row.Children.Add(hint);
            var item = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 0, 8, 0),
                Background = on ? palette.AccentSoft : palette.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = row,
            };
            item.PointerEntered += (_, _) =>
            {
                if (_index != index)
                {
                    _index = index;
                    RenderList();
                }
            };
            item.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
                {
                    Run(command);
                    e.Handled = true;
                }
            };
            _list.Children.Add(item);
        }
    }

    private static Border Kbd(string text)
    {
        var palette = Ui.P;
        return new Border
        {
            Height = 18,
            Padding = new Thickness(5, 0, 5, 0),
            CornerRadius = new CornerRadius(3),
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            Background = palette.SurfaceAlt,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Text(text, 9.5, palette.Muted, mono: true),
        };
    }
}
