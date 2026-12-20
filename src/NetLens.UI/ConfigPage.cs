namespace NetLens.UI;

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using NetLens.Application.Dto;

/// <summary>
/// 配置中心页（原型「配置中心」入口的落地形态）：抓包环境 / 网络接口 / 运行中应用。
/// 只读展示视图模型已加载的真实状态；「刷新环境」重新调用 <see cref="CaptureViewModel.LoadAsync"/>。
/// </summary>
internal sealed class ConfigPage
{
    private readonly CaptureViewModel _capture;
    private readonly MainWindow _host;
    private readonly TextBlock _driver;
    private readonly TextBlock _mode;
    private readonly TextBlock _bpf;
    private readonly TextBlock _maxPackets;
    private readonly TextBlock _theme;
    private readonly TextBlock _appCount;

    /// <summary>构建配置中心页。</summary>
    /// <param name="capture">抓包视图模型。</param>
    /// <param name="host">宿主窗口。</param>
    public ConfigPage(CaptureViewModel capture, MainWindow host)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(host);
        _capture = capture;
        _host = host;
        var palette = Ui.P;
        _driver = ValueText();
        _mode = ValueText();
        _bpf = ValueText();
        _maxPackets = ValueText();
        _theme = ValueText();
        _appCount = ValueText();

        var stack = Ui.VStack(12);
        stack.Margin = new Thickness(16);

        var title = Ui.HStack(8);
        title.Children.Add(Ui.Icon("gear", 16, palette.Text));
        title.Children.Add(Ui.Text("配置中心", 16, palette.Text, FontWeight.SemiBold));
        var refresh = Ui.Clickable(
            Ui.Text("刷新环境", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(() => _capture.LoadAsync()),
            border: palette.Border,
            radius: 999,
            padding: new Thickness(10, 3, 10, 3));
        title.Children.Add(refresh);
        stack.Children.Add(title);

        // 抓包环境
        var env = Ui.VStack(8);
        env.Children.Add(Ui.Text("抓包环境", 11, palette.Muted, FontWeight.SemiBold));
        var kv = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
            RowSpacing = 6,
            ColumnSpacing = 12,
        };
        AddKv(kv, 0, "抓包驱动", _driver);
        AddKv(kv, 1, "当前模式", _mode);
        AddKv(kv, 2, "BPF 过滤", _bpf);
        AddKv(kv, 3, "包数上限", _maxPackets);
        AddKv(kv, 4, "运行中应用", _appCount);
        AddKv(kv, 5, "外观主题", _theme);
        env.Children.Add(kv);
        stack.Children.Add(Ui.Card(env));

        // 网络接口
        var ifaceGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Height = 280, RowSpacing = 8 };
        ifaceGrid.Children.Add(Ui.Text("网络接口", 11, palette.Muted, FontWeight.SemiBold));
        var ifaceTable = Ui.TableList(
            BuildInterfaceColumns(),
            _capture.Interfaces,
            null,
            "未发现可抓包接口",
            "需要安装 Npcap 并以管理员身份运行；点「刷新环境」重试。",
            28);
        Grid.SetRow(ifaceTable, 1);
        ifaceGrid.Children.Add(ifaceTable);
        stack.Children.Add(Ui.Card(ifaceGrid));

        // 运行中应用
        var appGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Height = 280, RowSpacing = 8 };
        appGrid.Children.Add(Ui.Text("运行中应用（按应用抓包的目标）", 11, palette.Muted, FontWeight.SemiBold));
        var appTable = Ui.TableList(
            BuildAppColumns(),
            _capture.RunningApps,
            null,
            "未发现运行中应用",
            "无法读取进程目录时列表为空；按应用抓包需要先选择应用。",
            28);
        Grid.SetRow(appTable, 1);
        appGrid.Children.Add(appTable);
        stack.Children.Add(Ui.Card(appGrid));

        Root = new Border
        {
            Background = palette.Bg,
            Child = new ScrollViewer
            {
                Content = stack,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };

        _capture.PropertyChanged += OnCaptureChanged;
        UpdateValues();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.DriverText) or nameof(CaptureViewModel.SelectedMode) or nameof(CaptureViewModel.BpfFilter) or nameof(CaptureViewModel.MaxPacketsText))
        {
            UpdateValues();
        }
    }

    private void UpdateValues()
    {
        _driver.Text = _capture.DriverText;
        _mode.Text = _capture.SelectedMode;
        _bpf.Text = string.IsNullOrWhiteSpace(_capture.BpfFilter) ? "无" : _capture.BpfFilter;
        _maxPackets.Text = string.IsNullOrWhiteSpace(_capture.MaxPacketsText) ? "不限" : _capture.MaxPacketsText;
        _appCount.Text = $"{_capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个";
        _theme.Text = Application.Current?.ActualThemeVariant == ThemeVariant.Dark ? "暗色（跟随系统）" : "亮色（跟随系统）";
    }

    private static IReadOnlyList<UiColumn<NetworkInterfaceDto>> BuildInterfaceColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<NetworkInterfaceDto>("名称", new GridLength(150), item => Ui.Text(item.Name, 11, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<NetworkInterfaceDto>("状态", new GridLength(58), item => Ui.ProtoTag(item.IsUp ? "启用" : "停用", item.IsUp ? "dec" : "unknown")),
            new UiColumn<NetworkInterfaceDto>("回环", new GridLength(44), item => Ui.Text(item.IsLoopback ? "是" : "否", 10.5, palette.Muted)),
            new UiColumn<NetworkInterfaceDto>("地址", new GridLength(200), item => Ui.Text(item.Addresses.Count == 0 ? "—" : string.Join(" · ", item.Addresses), 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<NetworkInterfaceDto>("ID", new GridLength(1, GridUnitType.Star), item => Ui.Text(item.Id, 10, palette.Muted, mono: true, ellipsis: true)),
        ];
    }

    private static IReadOnlyList<UiColumn<RunningAppDto>> BuildAppColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<RunningAppDto>("名称", new GridLength(170), item => Ui.Text(item.Name, 11, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<RunningAppDto>("PID", new GridLength(72), item => Ui.Text(item.Pid.ToString(CultureInfo.InvariantCulture), 10.5, palette.Muted, mono: true), Right: true),
            new UiColumn<RunningAppDto>("路径", new GridLength(1, GridUnitType.Star), item => Ui.Text(string.IsNullOrEmpty(item.Path) ? "—" : item.Path, 10, palette.Muted, mono: true, ellipsis: true)),
        ];
    }

    private static SelectableTextBlock ValueText() => new()
    {
        Text = "—",
        FontSize = 11,
        Foreground = Ui.P.Text,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Right,
        TextAlignment = TextAlignment.Right,
    };

    private static void AddKv(Grid grid, int row, string label, Control value)
    {
        var key = Ui.Text(label, 11, Ui.P.Muted);
        Grid.SetRow(key, row);
        Grid.SetColumn(key, 0);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        grid.Children.Add(key);
        grid.Children.Add(value);
    }
}
