namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Services.Codec;
using NetLens.UI.Services;

/// <summary>
/// 封包比对面板（UI 规范 §26.4.11）：左右两侧可粘贴 Hex / 文本或从当前选中包填入，
/// 按行做差异（<see cref="LineDiff"/>），支持隐藏无差异行、交换左右、复制统一 diff。
/// </summary>
internal sealed class ComparePanel
{
    private readonly MainWindow _host;
    private readonly Func<PacketRowDto?> _currentPacket;
    private readonly Func<PacketRowDto, Task<PacketHexDto?>> _loadHex;
    private readonly TextBox _left;
    private readonly TextBox _right;
    private readonly TextBox _output;
    private readonly TextBlock _summary;
    private readonly TextBlock _status;
    private readonly TextBlock _hideLabel;
    private readonly Border _hideChip;
    private LineDiff.DiffResult? _last;
    private bool _hideEqual;

    /// <summary>构造封包比对面板。</summary>
    /// <param name="host">宿主窗口（复制 / 异常兜底）。</param>
    /// <param name="ui">界面服务。</param>
    /// <param name="currentPacket">当前选中包（可为空）。</param>
    /// <param name="loadHex">读取指定包的字节（按当前来源路由到实时抓包或会话库）。</param>
    public ComparePanel(
        MainWindow host,
        UiServices ui,
        Func<PacketRowDto?> currentPacket,
        Func<PacketRowDto, Task<PacketHexDto?>> loadHex)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(currentPacket);
        ArgumentNullException.ThrowIfNull(loadHex);
        _host = host;
        _currentPacket = currentPacket;
        _loadHex = loadHex;
        var palette = Ui.P;

        _summary = Ui.Text(string.Empty, 10, palette.Muted, mono: true);
        _status = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        var header = Ui.HStack(6);
        header.Children.Add(Ui.Icon("share", 13, palette.Text));
        header.Children.Add(Ui.Text("封包比对", 12, palette.Text, FontWeight.SemiBold));
        header.Children.Add(_summary);

        _left = Ui.TextArea("左侧：粘贴 Hex / 文本，或点「填入当前包」", wrap: false);
        _right = Ui.TextArea("右侧：粘贴 Hex / 文本，或点「填入当前包」", wrap: false);
        _left.MinHeight = 110;
        _right.MinHeight = 110;
        _left.Height = 140;
        _right.Height = 140;

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 8,
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            RowSpacing = 4,
        };
        var leftHead = SideHeader("左", () => _ = _host.RunSafeAsync(() => FillAsync(_left)));
        var rightHead = SideHeader("右", () => _ = _host.RunSafeAsync(() => FillAsync(_right)));
        grid.Children.Add(leftHead);
        Grid.SetColumn(rightHead, 1);
        grid.Children.Add(rightHead);
        Grid.SetRow(_left, 1);
        grid.Children.Add(_left);
        Grid.SetRow(_right, 1);
        Grid.SetColumn(_right, 1);
        grid.Children.Add(_right);

        _hideLabel = Ui.Text("隐藏无差异行：关", 10.5, palette.Muted);
        _hideChip = Ui.Clickable(_hideLabel, ToggleHideEqual, border: palette.Border, radius: 999, padding: new Thickness(8, 3, 8, 3));
        var actions = Ui.HStack(6);
        actions.Children.Add(Ui.Clickable(
            Ui.Text("比对", 10.5, palette.AccentFg, FontWeight.SemiBold),
            Compare,
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        actions.Children.Add(ActionButton("交换左右", Swap));
        actions.Children.Add(_hideChip);
        actions.Children.Add(ActionButton("清空", Clear));
        actions.Children.Add(ActionButton("复制差异", () => _ = _host.RunSafeAsync(CopyAsync)));

        _output = Ui.TextArea("比对结果（统一 diff：- 左 / + 右 / 空格 相同）", readOnly: true, wrap: false);

        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*"),
            RowSpacing = 8,
            Margin = new Thickness(12, 10, 12, 10),
        };
        body.Children.Add(header);
        Grid.SetRow(grid, 1);
        body.Children.Add(grid);
        Grid.SetRow(actions, 2);
        body.Children.Add(actions);
        Grid.SetRow(_status, 3);
        body.Children.Add(_status);
        Grid.SetRow(_output, 4);
        body.Children.Add(_output);
        Root = body;
        UpdateSummary();
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>切到本面板时刷新提示（不改两侧输入）。</summary>
    public void Activate() => UpdateSummary();

    private static StackPanel SideHeader(string title, Action fill)
    {
        var palette = Ui.P;
        var row = Ui.HStack(6);
        row.Children.Add(Ui.Text(title, 10.5, palette.Text, FontWeight.SemiBold));
        row.Children.Add(ActionButton("填入当前包", fill));
        return row;
    }

    private static Border ActionButton(string text, Action onClick) =>
        Ui.Clickable(Ui.Text(text, 10.5, Ui.P.Muted), onClick, border: Ui.P.Border, radius: 999, padding: new Thickness(8, 3, 8, 3));

    private async Task FillAsync(TextBox target)
    {
        if (_currentPacket() is not { } packet)
        {
            _status.Text = "未选择封包：先在「详情」或「封包」面板选一条包，或直接粘贴 Hex / 文本";
            return;
        }

        var dto = await _loadHex(packet).ConfigureAwait(true);
        if (dto is null)
        {
            _status.Text = $"读取包 #{packet.Sequence.ToString(CultureInfo.InvariantCulture)} 字节失败";
            return;
        }

        if (dto.Unavailable)
        {
            _status.Text = dto.SourceNote ?? "当前字节来源不可用";
            return;
        }

        target.Text = HexDumpFormatter.Format(dto.Hex);
        _status.Text = $"已填入包 #{packet.Sequence.ToString(CultureInfo.InvariantCulture)}（{dto.TotalBytes.ToString(CultureInfo.InvariantCulture)} B）";
    }

    private void Compare()
    {
        _last = PacketCompareService.Compare(_left.Text, _right.Text);
        RenderOutput();
    }

    private void ToggleHideEqual()
    {
        _hideEqual = !_hideEqual;
        _hideLabel.Text = _hideEqual ? "隐藏无差异行：开" : "隐藏无差异行：关";
        _hideLabel.Foreground = _hideEqual ? Ui.P.AccentText : Ui.P.Muted;
        _hideLabel.FontWeight = _hideEqual ? FontWeight.SemiBold : FontWeight.Normal;
        if (_last is not null)
        {
            RenderOutput();
        }
    }

    private void Swap()
    {
        (_left.Text, _right.Text) = (_right.Text, _left.Text);
        if (_last is not null)
        {
            Compare();
        }
    }

    private void Clear()
    {
        _left.Text = string.Empty;
        _right.Text = string.Empty;
        _output.Text = string.Empty;
        _last = null;
        _status.Text = string.Empty;
        UpdateSummary();
    }

    private void RenderOutput()
    {
        if (_last is null)
        {
            return;
        }

        _output.Text = _last.UnifiedText(_hideEqual);
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (_last is null)
        {
            _summary.Text = "两侧可粘贴 Hex / 文本，或从当前选中包填入";
            return;
        }

        _summary.Text = _last.Identical
            ? $"两侧一致 · {_last.LeftLines.Count.ToString(CultureInfo.InvariantCulture)} 行"
            : $"差异：+{_last.Added.ToString(CultureInfo.InvariantCulture)} / -{_last.Removed.ToString(CultureInfo.InvariantCulture)} 行 · {_last.ChangedBlocks.ToString(CultureInfo.InvariantCulture)} 个差异块";
    }

    private Task CopyAsync()
    {
        if (_last is null)
        {
            _status.Text = "还没有比对结果：先点「比对」";
            return Task.CompletedTask;
        }

        return _host.CopyAsync(_last.UnifiedText(_hideEqual));
    }
}
