namespace NetLens.UI;

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.UI.Services;

/// <summary>
/// 追踪流窗口：左侧会话流列表（<see cref="FollowStreamViewModel.Flows"/>），右侧重组文本 / Hex 转储，
/// 支持「Hex 转储」切换、复制与刷新。视图零业务逻辑，只绑定视图模型并转发选择事件。
/// </summary>
internal sealed class FollowStreamWindow : Window
{
    private readonly FollowStreamViewModel _vm;
    private readonly long _sessionId;
    private readonly IClipboardService _clipboard;
    private readonly SelectableTextBlock _stream;
    private readonly TextBlock _status;
    private readonly TextBlock _summary;
    private readonly TextBlock _hexLabel;
    private readonly Border _hexButton;

    /// <summary>构建追踪流窗口。</summary>
    /// <param name="vm">追踪流视图模型（组合根单例）。</param>
    /// <param name="sessionId">要追踪的会话 ID。</param>
    /// <param name="clipboard">剪贴板服务（§30.3）。</param>
    public FollowStreamWindow(FollowStreamViewModel vm, long sessionId, IClipboardService clipboard)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(clipboard);
        _vm = vm;
        _sessionId = sessionId;
        _clipboard = clipboard;
        var palette = Ui.P;
        Title = $"追踪流 · 会话 #{sessionId.ToString(CultureInfo.InvariantCulture)}";
        Width = 1080;
        Height = 680;
        MinWidth = 760;
        MinHeight = 480;
        Background = palette.Bg;

        _summary = Ui.Text("加载中…", 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        _status = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);

        _hexLabel = Ui.Text("Hex 转储", 10.5, palette.Text);
        _hexButton = Ui.Clickable(
            _hexLabel,
            () => _ = RunSafeAsync(ToggleHexAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(9, 3, 9, 3));
        var copy = Ui.Clickable(
            Ui.Text("复制文本", 10.5, palette.Text),
            () => _ = RunSafeAsync(CopyAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(9, 3, 9, 3));
        var refresh = Ui.Clickable(
            Ui.Text("刷新", 10.5, palette.Text),
            () => _ = RunSafeAsync(ReloadAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(9, 3, 9, 3));
        var buttons = Ui.HStack(6);
        buttons.Children.Add(_hexButton);
        buttons.Children.Add(copy);
        buttons.Children.Add(refresh);
        buttons.VerticalAlignment = VerticalAlignment.Center;

        var toolbar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(12, 0, 12, 0),
        };
        Grid.SetColumn(_summary, 0);
        Grid.SetColumn(buttons, 1);
        toolbar.Children.Add(_summary);
        toolbar.Children.Add(buttons);
        var top = new Border
        {
            Height = 44,
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = toolbar,
        };

        var flowColumns = new List<UiColumn<FlowSummaryDto>>
        {
            new("流", new GridLength(46), flow => Ui.Text($"#{flow.FlowId.ToString(CultureInfo.InvariantCulture)}", 10, palette.Muted, mono: true)),
            new("流键", new GridLength(1, GridUnitType.Star), flow => Ui.Text(flow.FlowKey, 10.5, palette.Text, mono: true, ellipsis: true)),
            new("应用", new GridLength(64), flow => Ui.ProtoTag(TrafficAnalysis.ProtocolLabel(flow.Application), TrafficAnalysis.ProtoKeyOf(TrafficAnalysis.ProtocolLabel(flow.Application)))),
            new("包", new GridLength(38), flow => Ui.Text(flow.Packets.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
        };
        var flowList = Ui.TableList(
            flowColumns,
            _vm.Flows,
            flow => _ = RunSafeAsync(() => SelectFlowAsync(flow)),
            "当前会话没有可追踪的流",
            "先在「抓包工作台」抓包或在「会话管理」导入抓包文件，再打开追踪流。",
            30);
        var left = new Border
        {
            Width = 360,
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Child = flowList,
        };

        _stream = new SelectableTextBlock
        {
            Text = string.Empty,
            FontFamily = Ui.MonoFont,
            FontSize = 11,
            Foreground = palette.Text,
            TextWrapping = TextWrapping.NoWrap,
        };
        var streamScroll = new ScrollViewer
        {
            Content = _stream,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var rightBody = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        rightBody.Children.Add(streamScroll);
        Grid.SetRow(_status, 1);
        _status.Margin = new Thickness(0, 6, 0, 0);
        rightBody.Children.Add(_status);
        var right = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Child = rightBody,
        };

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(12, 10, 12, 12),
        };
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { top, body },
        };
        Grid.SetRow(body, 1);

        Opened += (_, _) => _ = RunSafeAsync(ReloadAsync);
        Closed += (_, _) => _vm.PropertyChanged -= OnVmChanged;
        _vm.PropertyChanged += OnVmChanged;
        UpdateAll();
    }

    private async Task ReloadAsync()
    {
        await _vm.LoadFlowsAsync(_sessionId).ConfigureAwait(true);
        UpdateAll();
        if (_vm.SelectedFlow is not null)
        {
            await _vm.FollowSelectedAsync().ConfigureAwait(true);
            UpdateAll();
        }
    }

    private async Task SelectFlowAsync(FlowSummaryDto flow)
    {
        _vm.SelectedFlow = flow;
        await _vm.FollowSelectedAsync().ConfigureAwait(true);
        UpdateAll();
    }

    private async Task ToggleHexAsync()
    {
        _vm.HexMode = !_vm.HexMode;
        UpdateHexButton();
        if (_vm.SelectedFlow is not null)
        {
            await _vm.FollowSelectedAsync().ConfigureAwait(true);
        }

        UpdateAll();
    }

    private async Task CopyAsync() =>
        await _clipboard.SetTextAsync(_vm.StreamText).ConfigureAwait(true);

    private async Task RunSafeAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _vm.StatusText = $"失败：追踪流窗口异常：{ex.Message}";
            UpdateAll();
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FollowStreamViewModel.StreamText) or nameof(FollowStreamViewModel.StatusText) or nameof(FollowStreamViewModel.SelectedFlow) or nameof(FollowStreamViewModel.SelectedSummary) or nameof(FollowStreamViewModel.HexMode))
        {
            UpdateAll();
        }
    }

    private void UpdateAll()
    {
        _summary.Text = _vm.SelectedSummary;
        _status.Text = _vm.StatusText;
        _stream.Text = _vm.StreamText;
        UpdateHexButton();
    }

    private void UpdateHexButton()
    {
        var palette = Ui.P;
        _hexButton.Background = _vm.HexMode ? palette.AccentSoft : palette.Surface;
        _hexLabel.Foreground = _vm.HexMode ? palette.AccentText : palette.Text;
        _hexLabel.FontWeight = _vm.HexMode ? FontWeight.SemiBold : FontWeight.Normal;
    }
}
