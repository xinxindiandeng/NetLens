namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering;
using NetLens.Kernel.Models;

/// <summary>
/// 字节查看器虚拟化控件（§24.2）：只按视口可见行生成并绘制文本（表头两行 + 数据行），
/// 支持 8 / 16 / 32 每行、协议分区色带、选区备注下划线、拖选与双击选字节、选区高亮与逐字节悬停命中。
/// 控件测量为完整内容尺寸（由外层 ScrollViewer 滚动），绘制时按可见视口裁剪行，行数再多也只画视口内的那几行。
/// </summary>
internal sealed class HexTextView : Control, ICustomHitTest
{
    private const double DefaultFontSize = 11.5;
    private const double MinLineHeight = 20;
    /// <summary>原型 .hrow / .hcolhead 的左右内边距（14px）。</summary>
    private const double PadX = 14;
    /// <summary>原型 .hexpane 的上下内边距（2px 顶 / 8px 底）。</summary>
    private const double PadTop = 2;
    private const double PadBottom = 8;
    private const char WideCharThreshold = '\u2E7F';
    private const double MaxTextWidth = 100000;
    /// <summary>字号缩放下限：再小就看不清字节，宁可保留横向滚动。</summary>
    private const double MinScale = 0.72;

    private readonly Typeface _typeface;
    private readonly double _baseCharWidth;
    private readonly double _baseLineHeight;
    private readonly double _baseTextOffsetY;
    private readonly double _baseUnderlineY;
    private double _charWidth;
    private double _lineHeight;
    private double _textOffsetY;
    private double _underlineY;
    private double _scale = 1;
    private double _fitWidth;
    private HexDump? _dump;
    private string _message = string.Empty;
    private IReadOnlyList<HexSegment> _bands = [];
    private IReadOnlyList<HexMark> _marks = [];
    private int _selectionStart;
    private int _selectionEnd;
    private int _anchor = -1;
    private bool _dragging;
    private Rect _viewport;
    private UiPalette? _palette;
    private IBrush? _selectionBrush;
    private IPen? _underlinePen;

    /// <summary>构造虚拟化字节视图（字体与度量在构造时按等宽字体实测一次）。</summary>
    public HexTextView()
    {
        Focusable = true;
        ClipToBounds = true;
        _typeface = new Typeface(Ui.MonoFont);
        var sample = new FormattedText(
            "0000000000000000",
            CultureInfo.InvariantCulture,
            Avalonia.Media.FlowDirection.LeftToRight,
            _typeface,
            DefaultFontSize,
            Ui.P.Text);
        _charWidth = sample.WidthIncludingTrailingWhitespace > 0
            ? sample.WidthIncludingTrailingWhitespace / 16
            : 6.3;
        var measuredHeight = sample.Height > 0 ? sample.Height : DefaultFontSize * 1.35;
        _baseCharWidth = _charWidth;
        _baseLineHeight = Math.Max(MinLineHeight, Math.Ceiling(measuredHeight));
        _baseTextOffsetY = Math.Max(0, (_baseLineHeight - measuredHeight) / 2);
        var baseline = sample.Baseline > 0 ? sample.Baseline : measuredHeight * 0.8;
        _baseUnderlineY = _baseTextOffsetY + baseline + 1;
        ApplyScale();
        EffectiveViewportChanged += OnEffectiveViewportChanged;
    }

    /// <summary>选区变化（拖选、双击、键盘全选）时触发，供宿主刷新选区信息条。</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Ctrl+C 请求（宿主执行复制动作）。</summary>
    public event EventHandler? CopyRequested;

    /// <summary>当前转储（纯文本消息状态下为 <c>null</c>）。</summary>
    public HexDump? Dump => _dump;

    /// <summary>纯文本消息（读取失败 / 来源不可用 / 空态提示）。</summary>
    public string Message => _message;

    /// <summary>选区起点字符索引（转储文本坐标）。</summary>
    public int SelectionStart
    {
        get => _selectionStart;
        set => SetSelection(value, _selectionEnd);
    }

    /// <summary>选区终点字符索引（不含）。</summary>
    public int SelectionEnd
    {
        get => _selectionEnd;
        set => SetSelection(_selectionStart, value);
    }

    /// <summary>是否有选区（起点小于终点）。</summary>
    public bool HasSelection => _selectionEnd > _selectionStart;

    /// <summary>单行高度（像素），滚动到行时用于换算偏移。</summary>
    public double LineHeight => _lineHeight;

    /// <summary>基准字符宽（未缩放的 10.5 号等宽字宽），供宿主按宽度挑选每行字节数。</summary>
    public double CharWidth => _baseCharWidth;

    /// <summary>
    /// 按可用宽度缩放字号：内容（整行）比容器宽时按比例缩小（下限 <see cref="MinScale"/>），
    /// 让字节区跟随面板容器而不是横向溢出一屏；宽裕时不放大（保持 100%）。
    /// </summary>
    /// <param name="availableWidth">可用宽度（像素，已扣除纵向滚动条）。</param>
    public void FitWidth(double availableWidth)
    {
        _fitWidth = availableWidth;
        var content = HexViewLayout.ContentWidth(_dump, _message, _baseCharWidth);
        if (availableWidth <= 0 || content <= 0)
        {
            return;
        }

        var scale = Math.Clamp(availableWidth / content, MinScale, 1.0);
        if (Math.Abs(scale - _scale) < 0.01)
        {
            return;
        }

        _scale = scale;
        ApplyScale();
    }

    /// <summary>按当前适配比例重算字符宽 / 行高 / 下划线位置（绘制与命中测试共用这些度量）。</summary>
    private void ApplyScale()
    {
        _charWidth = _baseCharWidth * _scale;
        _lineHeight = Math.Max(1, Math.Round(_baseLineHeight * _scale));
        _textOffsetY = _baseTextOffsetY * _scale;
        _underlineY = _baseUnderlineY * _scale;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>设置转储与叠加样式（色带 / 备注标记），并按新转储夹取旧选区。</summary>
    /// <param name="dump">转储（<c>null</c> 表示只显示消息）。</param>
    /// <param name="bands">协议分区色带片段（Hex 列 + 文本列，按起点升序）。</param>
    /// <param name="marks">选区备注标记片段（Hex 列 + 文本列，按起点升序）。</param>
    public void SetDump(HexDump? dump, IReadOnlyList<HexSegment>? bands = null, IReadOnlyList<HexMark>? marks = null)
    {
        _dump = dump;
        _message = string.Empty;
        _bands = bands ?? [];
        _marks = marks ?? [];
        _selectionStart = ClampChar(_selectionStart);
        _selectionEnd = ClampChar(_selectionEnd);
        InvalidateMeasure();
        InvalidateVisual();
        FitWidth(_fitWidth);
    }

    /// <summary>清空转储并显示纯文本消息（空串即空白）。</summary>
    /// <param name="message">消息文本（可含 <c>\n</c> 换行）。</param>
    public void SetMessage(string? message)
    {
        _dump = null;
        _bands = [];
        _marks = [];
        _selectionStart = 0;
        _selectionEnd = 0;
        _anchor = -1;
        _dragging = false;
        _message = message ?? string.Empty;
        InvalidateMeasure();
        InvalidateVisual();
        FitWidth(_fitWidth);
    }

    /// <summary>清空内容（空态）。</summary>
    public void Clear() => SetMessage(string.Empty);

    /// <summary>设置选区（两端都会夹到当前转储的正文范围内）。</summary>
    /// <param name="start">起点字符索引。</param>
    /// <param name="end">终点字符索引（不含）。</param>
    public void SetSelection(int start, int end)
    {
        var clampedStart = ClampChar(start);
        var clampedEnd = ClampChar(end);
        if (_selectionStart == clampedStart && _selectionEnd == clampedEnd)
        {
            return;
        }

        _selectionStart = clampedStart;
        _selectionEnd = clampedEnd;
        InvalidateVisual();
    }

    /// <summary>清空选区。</summary>
    public void ClearSelection() => SetSelection(0, 0);

    /// <summary>全选正文（Ctrl+A）。</summary>
    public void SelectAll()
    {
        if (_dump is not { Text.Length: > 0 } dump)
        {
            return;
        }

        SetSelection(dump.BodyStart, dump.Text.Length);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>把指定数据行对齐到视口顶部所需的滚动偏移。</summary>
    /// <param name="row">数据行号（0 起）。</param>
    public double OffsetForRow(int row) => HexViewLayout.OffsetForRow(row, _lineHeight);

    /// <summary>指针位置命中的字节偏移（Hex 列与文本列同一字节；表头 / 前缀 / 留白返回 <c>false</c>）。</summary>
    /// <param name="point">控件坐标（内容坐标，含滚动位移）。</param>
    /// <param name="index">字节偏移。</param>
    public bool TryGetByteAt(Point point, out int index) =>
        HexViewLayout.ByteAt(_dump, point.X - PadX, point.Y - PadTop, _charWidth, _lineHeight, out index);

    /// <inheritdoc />
    bool ICustomHitTest.HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = HexViewLayout.ContentWidth(_dump, _message, _charWidth) + (PadX * 2) + 2;
        var lines = _dump is not null ? HexViewLayout.TotalLines(_dump) : HexViewLayout.MessageLines(_message);
        var height = HexViewLayout.ContentHeight(lines, _lineHeight) + PadTop + PadBottom + 2;
        return new Size(Math.Ceiling(width), Math.Ceiling(height));
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var palette = Ui.P;
        UpdatePaletteResources(palette);
        var viewport = _viewport.Width > 0 && _viewport.Height > 0
            ? _viewport
            : new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (_dump is { } dump && dump.Text.Length > 0)
        {
            DrawHeaderBands(context, palette);
            var totalLines = HexViewLayout.TotalLines(dump);
            var (first, last) = HexViewLayout.VisibleLines(viewport.Top - PadTop, viewport.Bottom - PadTop, _lineHeight, totalLines);
            for (var line = first; line <= last; line++)
            {
                if (line < HexViewLayout.HeaderLines)
                {
                    DrawHeaderLine(context, dump, line, palette);
                }
                else
                {
                    DrawDataRow(context, dump, line, palette);
                }
            }

            return;
        }

        if (_message.Length > 0)
        {
            var lines = _message.Split('\n');
            var (first, last) = HexViewLayout.VisibleLines(viewport.Top - PadTop, viewport.Bottom - PadTop, _lineHeight, lines.Length);
            for (var line = first; line <= last; line++)
            {
                DrawText(context, lines[line], PadX, PadTop + (line * _lineHeight) + _textOffsetY, palette.Text);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_dump is not { Bytes.Length: > 0 } dump)
        {
            return;
        }

        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        var position = e.GetPosition(this);
        if (e.ClickCount >= 2)
        {
            if (TryGetByteAt(position, out var byteIndex) &&
                HexDumpFormatter.TrySelectRange(dump, byteIndex, 1, out var hitStart, out var hitEnd))
            {
                SetSelection(hitStart, hitEnd);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }

            e.Handled = true;
            return;
        }

        if (TryGetByteAt(position, out var clickedByte) &&
            HexDumpFormatter.TrySelectRange(dump, clickedByte, 1, out var clickedStart, out var clickedEnd))
        {
            // 单击即选中该字节（点在 Hex 分隔空格或文本列时也吸附到对应字节）
            _anchor = clickedStart;
            _dragging = true;
            e.Pointer.Capture(this);
            SetSelection(clickedStart, clickedEnd);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        var anchor = HexViewLayout.CharIndexAt(dump, position.X - PadX, position.Y - PadTop, _charWidth, _lineHeight);
        if (anchor < 0)
        {
            _anchor = -1;
            _dragging = false;
            SetSelection(0, 0);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        _anchor = anchor;
        _dragging = true;
        e.Pointer.Capture(this);
        SetSelection(anchor, Math.Min(anchor + 1, dump.Text.Length));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging || _dump is not { Bytes.Length: > 0 } dump || _anchor < 0)
        {
            return;
        }

        var position = e.GetPosition(this);
        var current = HexViewLayout.CharIndexAt(dump, position.X - PadX, position.Y - PadTop, _charWidth, _lineHeight);
        if (current < 0)
        {
            return;
        }

        var start = Math.Min(_anchor, current);
        var end = Math.Min(dump.Text.Length, Math.Max(_anchor, current) + 1);
        if (start == _selectionStart && end == _selectionEnd)
        {
            return;
        }

        SetSelection(start, end);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        _anchor = -1;
        e.Pointer.Capture(null);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
        _anchor = -1;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_dump is not null && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Key == Key.C)
            {
                CopyRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.A)
            {
                SelectAll();
                e.Handled = true;
                return;
            }
        }

        base.OnKeyDown(e);
    }

    private int ClampChar(int value)
    {
        if (_dump is not { Text.Length: > 0 } dump)
        {
            return 0;
        }

        return Math.Clamp(value, dump.BodyStart, dump.Text.Length);
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (_viewport == e.EffectiveViewport)
        {
            return;
        }

        _viewport = e.EffectiveViewport;
        InvalidateVisual();
    }

    private void UpdatePaletteResources(UiPalette palette)
    {
        if (ReferenceEquals(_palette, palette))
        {
            return;
        }

        _palette = palette;
        var accent = palette.Accent is ISolidColorBrush solid ? solid.Color : Color.FromRgb(0x00, 0x67, 0xC0);
        _selectionBrush = new SolidColorBrush(Color.FromArgb(0x59, accent.R, accent.G, accent.B));
        _underlinePen = new Pen(palette.Text, 1);
    }

    /// <summary>表头两行底色与分隔线（原型 .hcolhead 浅底 24px + .hsubhead 底边线）。</summary>
    private void DrawHeaderBands(DrawingContext context, UiPalette palette)
    {
        var width = Math.Max(Bounds.Width, 1);
        context.FillRectangle(palette.SurfaceAlt, new Rect(0, PadTop, width, _lineHeight));
        context.FillRectangle(palette.Divider, new Rect(0, PadTop + _lineHeight - 1, width, 1));
        context.FillRectangle(palette.Divider, new Rect(0, PadTop + (2 * _lineHeight) - 1, width, 1));
    }

    private void DrawHeaderLine(DrawingContext context, HexDump dump, int line, UiPalette palette)
    {
        var text = HexViewLayout.LineText(dump, line);
        if (text.Length == 0)
        {
            return;
        }

        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            Avalonia.Media.FlowDirection.LeftToRight,
            new Typeface(Ui.MonoFont, FontStyle.Normal, line == 0 ? FontWeight.SemiBold : FontWeight.Normal),
            DefaultFontSize * _scale,
            palette.Muted)
        {
            MaxTextWidth = MaxTextWidth,
        };
        context.DrawText(formatted, new Point(PadX, PadTop + (line * _lineHeight) + _textOffsetY));
    }

    private void DrawDataRow(DrawingContext context, HexDump dump, int line, UiPalette palette)
    {
        var lineStart = HexViewLayout.LineCharStart(dump, line);
        var lineText = HexViewLayout.LineText(dump, line);
        if (lineText.Length == 0)
        {
            return;
        }

        var top = PadTop + (line * _lineHeight);
        var runs = HexViewLayout.BuildRuns(lineStart, lineText.Length, _bands, _marks, _selectionStart, _selectionEnd);
        foreach (var run in runs)
        {
            if (run.Band is null && !run.Selected)
            {
                continue;
            }

            var x = PadX + ((run.Start - lineStart) * _charWidth);
            var rect = new Rect(x, top, run.Length * _charWidth, _lineHeight);
            if (run.Band is { } kind)
            {
                context.FillRectangle(DetailDock.BandBrush(kind), rect);
            }

            if (run.Selected && _selectionBrush is not null)
            {
                context.FillRectangle(_selectionBrush, rect);
            }
        }

        var textY = top + _textOffsetY;
        foreach (var run in runs)
        {
            DrawRunText(context, lineText, lineStart, run.Start, run.Length, textY, palette.Text);
            if (run.Noted && _underlinePen is not null)
            {
                var x0 = PadX + ((run.Start - lineStart) * _charWidth);
                var x1 = x0 + (run.Length * _charWidth);
                context.DrawLine(_underlinePen, new Point(x0, top + _underlineY), new Point(x1, top + _underlineY));
            }
        }
    }

    /// <summary>
    /// 绘制行内片段：等宽窄字符按连续段整段排版（起点按字符宽对齐），CJK 宽字符逐字落在各自字节格上，
    /// 保证文本列的多字节字符不会把后续字节挤歪。
    /// </summary>
    private void DrawRunText(DrawingContext context, string lineText, int lineStart, int runStart, int runLength, double y, IBrush foreground)
    {
        var offset = runStart - lineStart;
        var end = offset + runLength;
        var i = offset;
        while (i < end)
        {
            if (IsWide(lineText[i]))
            {
                DrawText(context, lineText.Substring(i, 1), PadX + (i * _charWidth), y, foreground);
                i++;
                continue;
            }

            var start = i;
            while (i < end && !IsWide(lineText[i]))
            {
                i++;
            }

            DrawText(context, lineText.Substring(start, i - start), PadX + (start * _charWidth), y, foreground);
        }
    }

    private void DrawText(DrawingContext context, string text, double x, double y, IBrush foreground)
    {
        if (text.Length == 0)
        {
            return;
        }

        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            Avalonia.Media.FlowDirection.LeftToRight,
            _typeface,
            DefaultFontSize * _scale,
            foreground)
        {
            MaxTextWidth = MaxTextWidth,
        };
        context.DrawText(formatted, new Point(x, y));
    }

    private static bool IsWide(char c) => c > WideCharThreshold;
}
