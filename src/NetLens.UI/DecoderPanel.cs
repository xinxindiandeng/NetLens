namespace NetLens.UI;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;

/// <summary>
/// 解码器面板（UI 规范 §26.4.12）：左侧内置可逆编解码器清单 → 右侧测试区
/// （解码 &gt;&gt; / &lt;&lt; 编码、复制结果、清空、刷新），失败显示中文原因与出错位置。
/// 仅本地计算，不联网、不执行脚本，不把输入内容写入日志。
/// </summary>
internal sealed class DecoderPanel
{
    private readonly MainWindow _host;
    private readonly DecoderViewModel _vm;
    private readonly Border _decodeButton;
    private readonly Border _encodeButton;
    private readonly TextBlock _stateTag;
    private readonly TextBlock _desc;
    private readonly TextBlock _inputLabel;
    private readonly TextBlock _outputLabel;
    private bool _loaded;

    /// <summary>构建解码器面板。</summary>
    /// <param name="host">宿主窗口（复制 / 异常兜底）。</param>
    /// <param name="vm">解码器视图模型。</param>
    public DecoderPanel(MainWindow host, DecoderViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _vm = vm;
        var palette = Ui.P;

        // 左侧：解码器清单
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Width = 300 };
        var leftHeader = Ui.HStack(8);
        leftHeader.Children.Add(Ui.Icon("cube", 14, palette.Text));
        leftHeader.Children.Add(Ui.Text("解码器", 12, palette.Text, FontWeight.SemiBold));
        leftHeader.Margin = new Thickness(0, 0, 0, 8);
        left.Children.Add(leftHeader);
        var list = Ui.TableList(
            BuildColumns(),
            _vm.Decoders,
            decoder => _vm.SelectedDecoder = decoder,
            "解码器加载中…",
            "内置可逆编解码器；插件解码器（XOR / AES / Protobuf 等）待接入。",
            28);
        Grid.SetRow(list, 1);
        left.Children.Add(list);

        // 右侧：状态 + 输入 + 操作 + 状态文本 + 输出
        var right = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,170,Auto,Auto,*"),
            RowSpacing = 8,
        };
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Tag("解码器", palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        _stateTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(_stateTag);
        _desc = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        header.Children.Add(_desc);
        right.Children.Add(header);

        var inputStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        _inputLabel = Ui.Text("输入", 10.5, palette.Muted, FontWeight.SemiBold);
        inputStack.Children.Add(_inputLabel);
        var input = Ui.TextArea("待解码 / 待编码的文本或 Hex");
        input.Bind(TextBox.TextProperty, new Binding(nameof(DecoderViewModel.Input)) { Source = _vm, Mode = BindingMode.TwoWay });
        Grid.SetRow(input, 1);
        inputStack.Children.Add(input);
        Grid.SetRow(inputStack, 1);
        right.Children.Add(inputStack);

        var buttons = Ui.HStack(6);
        _decodeButton = Ui.Clickable(
            Ui.Text("解码 >>", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(() => _vm.DecodeAsync()),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        buttons.Children.Add(_decodeButton);
        _encodeButton = Ui.Clickable(
            Ui.Text("<< 编码", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.EncodeAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        buttons.Children.Add(_encodeButton);
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("复制结果", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(CopyAsync),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("清空", 10.5, palette.Muted),
            _vm.Clear,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("刷新", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(() => _vm.RefreshAsync()),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        Grid.SetRow(buttons, 2);
        right.Children.Add(buttons);

        var status = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
        status.Bind(TextBlock.TextProperty, new Binding(nameof(DecoderViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 3);
        right.Children.Add(status);

        var outputStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        _outputLabel = Ui.Text("输出", 10.5, palette.Muted, FontWeight.SemiBold);
        outputStack.Children.Add(_outputLabel);
        var output = Ui.TextArea("转换结果", readOnly: true);
        output.Bind(TextBox.TextProperty, new Binding(nameof(DecoderViewModel.Output)) { Source = _vm });
        Grid.SetRow(output, 1);
        outputStack.Children.Add(output);
        Grid.SetRow(outputStack, 4);
        right.Children.Add(outputStack);

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(left);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        Root = root;

        _vm.PropertyChanged += OnVmChanged;
        UpdateState();
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>切到本面板时调用：首次自动加载解码器清单，并刷新状态显示。</summary>
    public void Activate()
    {
        UpdateState();
        if (!_loaded)
        {
            _loaded = true;
            _ = _host.RunSafeAsync(() => _vm.LoadAsync());
        }
    }

    private static IReadOnlyList<UiColumn<DecoderDto>> BuildColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<DecoderDto>("解码器", new GridLength(1, GridUnitType.Star), decoder => Ui.Text(decoder.Name, 11, palette.Text, ellipsis: true)),
            new UiColumn<DecoderDto>("方向", new GridLength(46), decoder => Ui.Text(
                decoder.CanEncode && decoder.CanDecode ? "双向" : decoder.CanEncode ? "编码" : "解码",
                10,
                palette.Muted,
                ellipsis: true)),
        ];
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DecoderViewModel.SelectedDecoder) or nameof(DecoderViewModel.CanDecode) or nameof(DecoderViewModel.CanEncode) or nameof(DecoderViewModel.SelectedDescription))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var palette = Ui.P;
        var decoder = _vm.SelectedDecoder;
        _stateTag.Text = decoder is null ? "未选择" : "本地可逆转换";
        _stateTag.Foreground = decoder is null ? palette.Muted : palette.OkFg;
        _desc.Text = _vm.SelectedDescription;
        _inputLabel.Text = decoder is { } selected ? $"输入 · {selected.Name}" : "输入";
        _outputLabel.Text = decoder is { } output
            ? $"输出 · {output.Name}（{(output.CanDecode && output.CanEncode ? "解码 / 编码" : output.CanDecode ? "仅解码" : "仅编码")}）"
            : "输出";
        _decodeButton.Opacity = _vm.CanDecode ? 1 : 0.45;
        _encodeButton.Opacity = _vm.CanEncode ? 1 : 0.45;
    }

    private Task CopyAsync()
    {
        if (string.IsNullOrEmpty(_vm.Output))
        {
            _vm.ReportStatus("没有可复制的结果。");
            return Task.CompletedTask;
        }

        _vm.ReportStatus("已复制结果");
        return _host.CopyAsync(_vm.Output);
    }
}
