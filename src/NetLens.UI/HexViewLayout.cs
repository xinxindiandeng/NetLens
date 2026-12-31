namespace NetLens.UI;

using NetLens.Kernel.Models;

/// <summary>
/// 字节查看器虚拟化布局纯函数（§24.2）：把转储文本按「固定行高 + 固定字符宽」切行，
/// 只计算视口内可见行、指针命中位置与行内样式片段；不依赖 Avalonia，可在无头测试中直接断言。
/// </summary>
internal static class HexViewLayout
{
    /// <summary>表头行数（列名 + 字节序号标尺）。</summary>
    public const int HeaderLines = 2;

    /// <summary>数据行数（空转储为 0）。</summary>
    /// <param name="dump">转储。</param>
    public static int RowCount(HexDump? dump)
    {
        if (dump is null || dump.Bytes.Length == 0)
        {
            return 0;
        }

        return (dump.Bytes.Length + dump.BytesPerRow - 1) / dump.BytesPerRow;
    }

    /// <summary>内容总行数（两行表头 + 数据行；空转储为 0）。</summary>
    /// <param name="dump">转储。</param>
    public static int TotalLines(HexDump? dump) =>
        dump is null || dump.Text.Length == 0 ? 0 : HeaderLines + RowCount(dump);

    /// <summary>纯文本消息的行数（按 <c>\n</c> 切分）。</summary>
    /// <param name="message">消息文本。</param>
    public static int MessageLines(string? message) =>
        string.IsNullOrEmpty(message) ? 0 : message.Split('\n').Length;

    /// <summary>内容总高度（行数 × 行高）。</summary>
    /// <param name="lineCount">行数。</param>
    /// <param name="lineHeight">行高（像素）。</param>
    public static double ContentHeight(int lineCount, double lineHeight) =>
        Math.Max(0, lineCount) * Math.Max(0, lineHeight);

    /// <summary>指定每行字节数时的行宽（字符数，含行尾竖线；与 <see cref="HexDumpFormatter"/> 的行格式一致）。</summary>
    /// <param name="bytesPerRow">每行字节数。</param>
    public static int RowChars(int bytesPerRow) => 17 + (4 * bytesPerRow) + ((bytesPerRow - 1) / 8);

    /// <summary>
    /// 按可用宽度选择每行字节数：32 → 16 → 8 里能完整放下的最大档；都放不下时返回 8，
    /// 由调用方再按比例缩放字号（<see cref="HexTextView.FitWidth"/>），避免字节区横向溢出堆叠。
    /// </summary>
    /// <param name="availableWidth">可用宽度（像素）。</param>
    /// <param name="charWidth">等宽字符宽（像素）。</param>
    public static int FitBytesPerRow(double availableWidth, double charWidth)
    {
        if (availableWidth <= 0 || charWidth <= 0)
        {
            return 8;
        }

        if (availableWidth >= RowChars(32) * charWidth)
        {
            return 32;
        }

        return availableWidth >= RowChars(16) * charWidth ? 16 : 8;
    }

    /// <summary>内容总宽度（最宽一行 × 字符宽；表头与消息按显示宽度计，CJK 占 2 列）。</summary>    /// <param name="dump">转储（可为空）。</param>
    /// <param name="message">纯文本消息（可为空）。</param>
    /// <param name="charWidth">等宽字符宽（像素）。</param>
    public static double ContentWidth(HexDump? dump, string? message, double charWidth)
    {
        if (charWidth <= 0)
        {
            return 0;
        }

        var columns = 0;
        if (dump is not null && dump.Text.Length > 0)
        {
            columns = dump.RowLength;
            for (var line = 0; line < HeaderLines; line++)
            {
                columns = Math.Max(columns, DisplayWidth(LineText(dump, line)));
            }
        }

        if (!string.IsNullOrEmpty(message))
        {
            foreach (var line in message.Split('\n'))
            {
                columns = Math.Max(columns, DisplayWidth(line));
            }
        }

        return columns * charWidth;
    }

    /// <summary>显示宽度：CJK（大于 U+2E7F）占 2 列，其余占 1 列。</summary>
    /// <param name="text">文本。</param>
    public static int DisplayWidth(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var width = 0;
        foreach (var c in text)
        {
            width += c > '\u2E7F' ? 2 : 1;
        }

        return width;
    }

    /// <summary>
    /// 视口内可见行（含端点，按内容坐标）：只返回与 [<paramref name="top"/>, <paramref name="bottom"/>)
    /// 相交的行，渲染时据此只为可见行建文本；无内容或视口为空时返回 <c>(1, 0)</c>。
    /// </summary>
    /// <param name="top">视口上沿（内容坐标）。</param>
    /// <param name="bottom">视口下沿（内容坐标，不含）。</param>
    /// <param name="lineHeight">行高。</param>
    /// <param name="totalLines">内容总行数。</param>
    public static (int First, int Last) VisibleLines(double top, double bottom, double lineHeight, int totalLines)
    {
        if (totalLines <= 0 || lineHeight <= 0 || bottom <= top)
        {
            return (1, 0);
        }

        var first = Math.Max(0, (int)Math.Floor(Math.Max(0, top) / lineHeight));
        var last = Math.Min(totalLines - 1, (int)Math.Ceiling(bottom / lineHeight) - 1);
        return last < first ? (1, 0) : (first, last);
    }

    /// <summary>内容行文本：表头取转储文本前两行，数据行按固定步长切片，越界返回空串。</summary>
    /// <param name="dump">转储。</param>
    /// <param name="line">内容行号（0 起）。</param>
    public static string LineText(HexDump dump, int line)
    {
        ArgumentNullException.ThrowIfNull(dump);
        if (line < 0 || dump.Text.Length == 0)
        {
            return string.Empty;
        }

        if (line < HeaderLines)
        {
            var start = 0;
            for (var i = 0; i < line; i++)
            {
                var nl = dump.Text.IndexOf('\n', start);
                if (nl < 0)
                {
                    return string.Empty;
                }

                start = nl + 1;
            }

            var end = dump.Text.IndexOf('\n', start);
            return end < 0 ? dump.Text[start..] : dump.Text[start..end];
        }

        var row = line - HeaderLines;
        if (row >= RowCount(dump))
        {
            return string.Empty;
        }

        var lineStart = dump.BodyStart + (row * (dump.RowLength + 1));
        return dump.Text.Substring(lineStart, dump.RowLength);
    }

    /// <summary>内容行首字符在转储文本中的索引；表头或越界返回 <c>-1</c>。</summary>
    /// <param name="dump">转储。</param>
    /// <param name="line">内容行号（0 起）。</param>
    public static int LineCharStart(HexDump dump, int line)
    {
        ArgumentNullException.ThrowIfNull(dump);
        return line < HeaderLines ? -1 : dump.BodyStart + ((line - HeaderLines) * (dump.RowLength + 1));
    }

    /// <summary>指针纵坐标命中的数据行（0 起）；落在表头或视口外返回 <c>-1</c>。</summary>
    /// <param name="y">纵坐标（内容坐标）。</param>
    /// <param name="lineHeight">行高。</param>
    public static int RowAtY(double y, double lineHeight)
    {
        if (lineHeight <= 0 || y < 0)
        {
            return -1;
        }

        var line = (int)Math.Floor(y / lineHeight);
        return line < HeaderLines ? -1 : line - HeaderLines;
    }

    /// <summary>指针横坐标命中的行内列号（0 起，按字符宽等分）。</summary>
    /// <param name="x">横坐标（内容坐标）。</param>
    /// <param name="charWidth">等宽字符宽。</param>
    public static int ColumnAtX(double x, double charWidth)
    {
        if (charWidth <= 0 || x < 0)
        {
            return 0;
        }

        return (int)Math.Floor(x / charWidth);
    }

    /// <summary>指针位置的字符索引（夹到转储文本范围内）；表头 / 无字节返回 <c>-1</c>。</summary>
    /// <param name="dump">转储。</param>
    /// <param name="x">横坐标（内容坐标）。</param>
    /// <param name="y">纵坐标（内容坐标）。</param>
    /// <param name="charWidth">等宽字符宽。</param>
    /// <param name="lineHeight">行高。</param>
    public static int CharIndexAt(HexDump? dump, double x, double y, double charWidth, double lineHeight)
    {
        if (dump is null || dump.Bytes.Length == 0 || dump.Text.Length == 0)
        {
            return -1;
        }

        var row = RowAtY(y, lineHeight);
        if (row < 0)
        {
            return -1;
        }

        row = Math.Min(row, RowCount(dump) - 1);
        var column = Math.Clamp(ColumnAtX(x, charWidth), 0, dump.RowLength);
        return dump.BodyStart + (row * (dump.RowLength + 1)) + column;
    }

    /// <summary>
    /// 指针位置命中的字节偏移（Hex 列与文本列都归到同一字节）；
    /// 表头、行号 / 偏移前缀、竖线与留白返回 <c>false</c>。
    /// </summary>
    /// <param name="dump">转储。</param>
    /// <param name="x">横坐标（内容坐标）。</param>
    /// <param name="y">纵坐标（内容坐标）。</param>
    /// <param name="charWidth">等宽字符宽。</param>
    /// <param name="lineHeight">行高。</param>
    /// <param name="index">字节偏移（相对当前转储的 0 号字节）。</param>
    public static bool ByteAt(HexDump? dump, double x, double y, double charWidth, double lineHeight, out int index)
    {
        index = 0;
        if (dump is null)
        {
            return false;
        }

        var charIndex = CharIndexAt(dump, x, y, charWidth, lineHeight);
        return charIndex >= 0 && HexDumpFormatter.TryByteAt(dump, charIndex, out index);
    }

    /// <summary>把指定数据行对齐到视口顶部的滚动偏移（含表头两行）。</summary>
    /// <param name="row">数据行号（0 起）。</param>
    /// <param name="lineHeight">行高。</param>
    public static double OffsetForRow(int row, double lineHeight) =>
        (HeaderLines + Math.Max(0, row)) * lineHeight;

    /// <summary>拖选排序：起点不大于终点。</summary>
    /// <param name="anchor">按下时的字符索引。</param>
    /// <param name="current">当前指针字符索引。</param>
    public static (int Start, int End) Order(int anchor, int current) =>
        anchor <= current ? (anchor, current) : (current, anchor);

    /// <summary>
    /// 把一行内相交的色带 / 备注 / 选区切成不重叠的样式片段（按起点升序，完整覆盖该行）。
    /// <paramref name="bands"/> 与 <paramref name="marks"/> 需按 <c>Start</c> 升序（两列合并排序后的形态）。
    /// </summary>
    /// <param name="lineStart">行首字符索引（转储文本坐标）。</param>
    /// <param name="lineLength">行字符数。</param>
    /// <param name="bands">协议分区色带片段（Hex 列 + 文本列）。</param>
    /// <param name="marks">备注标记片段（Hex 列 + 文本列）。</param>
    /// <param name="selectionStart">选区起点字符索引。</param>
    /// <param name="selectionEnd">选区终点字符索引（不含）。</param>
    public static IReadOnlyList<HexViewRun> BuildRuns(
        int lineStart,
        int lineLength,
        IReadOnlyList<HexSegment>? bands,
        IReadOnlyList<HexMark>? marks,
        int selectionStart,
        int selectionEnd)
    {
        var runs = new List<HexViewRun>();
        if (lineLength <= 0)
        {
            return runs;
        }

        var lineEnd = lineStart + lineLength;
        var breaks = new SortedSet<int> { lineStart, lineEnd };
        if (bands is not null)
        {
            for (var i = FirstRelevant(bands, lineStart, static s => s.Start, static s => s.Start + s.Length); i < bands.Count; i++)
            {
                var segment = bands[i];
                if (segment.Start >= lineEnd)
                {
                    break;
                }

                AddBreak(breaks, segment.Start, segment.Start + segment.Length, lineStart, lineEnd);
            }
        }

        if (marks is not null)
        {
            for (var i = FirstRelevant(marks, lineStart, static m => m.Start, static m => m.Start + m.Length); i < marks.Count; i++)
            {
                var mark = marks[i];
                if (mark.Start >= lineEnd)
                {
                    break;
                }

                AddBreak(breaks, mark.Start, mark.Start + mark.Length, lineStart, lineEnd);
            }
        }

        if (selectionEnd > selectionStart)
        {
            AddBreak(breaks, selectionStart, selectionEnd, lineStart, lineEnd);
        }

        var points = breaks.ToArray();
        var bandCursor = bands is null ? 0 : FirstRelevant(bands, lineStart, static s => s.Start, static s => s.Start + s.Length);
        var markCursor = marks is null ? 0 : FirstRelevant(marks, lineStart, static m => m.Start, static m => m.Start + m.Length);
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var start = points[i];
            var length = points[i + 1] - start;
            if (length <= 0)
            {
                continue;
            }

            ByteRegionKind? band = null;
            if (bands is not null)
            {
                while (bandCursor < bands.Count && bands[bandCursor].Start + bands[bandCursor].Length <= start)
                {
                    bandCursor++;
                }

                if (bandCursor < bands.Count && bands[bandCursor].Start <= start)
                {
                    band = bands[bandCursor].Kind;
                }
            }

            var noted = false;
            if (marks is not null)
            {
                while (markCursor < marks.Count && marks[markCursor].Start + marks[markCursor].Length <= start)
                {
                    markCursor++;
                }

                noted = markCursor < marks.Count && marks[markCursor].Start <= start;
            }

            var selected = selectionEnd > selectionStart && start >= selectionStart && start < selectionEnd;
            runs.Add(new HexViewRun(start, length, band, noted, selected));
        }

        return runs;
    }

    private static void AddBreak(SortedSet<int> breaks, int start, int end, int lineStart, int lineEnd)
    {
        if (end <= lineStart || start >= lineEnd)
        {
            return;
        }

        breaks.Add(Math.Clamp(start, lineStart, lineEnd));
        breaks.Add(Math.Clamp(end, lineStart, lineEnd));
    }

    /// <summary>升序片段表中第一个「结束位置 &gt; 行首」的片段下标（含跨到行首的那一段）。</summary>
    private static int FirstRelevant<T>(IReadOnlyList<T> list, int lineStart, Func<T, int> startOf, Func<T, int> endOf)
    {
        var low = 0;
        var high = list.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (startOf(list[mid]) < lineStart)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        // 片段互不重叠且升序，最多前一段会跨过 lineStart
        if (low > 0 && endOf(list[low - 1]) > lineStart)
        {
            low--;
        }

        return low;
    }
}

/// <summary>数据行内的样式片段：字符区间（转储文本坐标）+ 色带 / 备注 / 选区标记。</summary>
/// <param name="Start">起始字符索引。</param>
/// <param name="Length">字符数。</param>
/// <param name="Band">协议分区色带类型（无则 <c>null</c>）。</param>
/// <param name="Noted">是否有选区备注（行内加下划线）。</param>
/// <param name="Selected">是否在选区内。</param>
internal readonly record struct HexViewRun(int Start, int Length, ByteRegionKind? Band, bool Noted, bool Selected);
