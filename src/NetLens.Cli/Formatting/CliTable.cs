namespace NetLens.Cli.Formatting;

/// <summary>
/// 按显示宽度对齐的简单文本表格：自动按表头与各列内容的最大显示宽度补空格，
/// 支持列级右对齐（数值列），中英文混排（网卡名、会话名、流键）也能对齐。
/// </summary>
public sealed class CliTable
{
    private readonly List<Column> _columns = [];
    private readonly List<string[]> _rows = [];

    /// <summary>追加一列。</summary>
    /// <param name="header">表头文本（调用方已本地化）。</param>
    /// <param name="rightAlign">是否右对齐（数值列通常为 <c>true</c>）。</param>
    public CliTable AddColumn(string header, bool rightAlign = false)
    {
        _columns.Add(new Column(header ?? string.Empty, rightAlign));
        return this;
    }

    /// <summary>追加一行；单元格数量必须与列数一致。</summary>
    public CliTable AddRow(params string[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Length != _columns.Count)
        {
            throw new ArgumentException($"表格列数为 {_columns.Count}，但提供了 {cells.Length} 个单元格。", nameof(cells));
        }

        _rows.Add([.. cells.Select(cell => cell ?? string.Empty)]);
        return this;
    }

    /// <summary>把表格写入指定输出（每列以单个空格分隔，最后一列右侧不补空格）。</summary>
    public void Print(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (_columns.Count == 0)
        {
            return;
        }

        var widths = new int[_columns.Count];
        for (var i = 0; i < _columns.Count; i++)
        {
            widths[i] = TextWidth.Measure(_columns[i].Header);
            foreach (var row in _rows)
            {
                widths[i] = Math.Max(widths[i], TextWidth.Measure(row[i]));
            }
        }

        writer.WriteLine(FormatRow([.. _columns.Select(column => column.Header)], widths));
        foreach (var row in _rows)
        {
            writer.WriteLine(FormatRow(row, widths));
        }
    }

    private string FormatRow(string[] cells, int[] widths)
    {
        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < cells.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            var last = i == cells.Length - 1;
            var right = _columns[i].RightAlign;
            if (i == 0)
            {
                builder.Append(right ? TextWidth.PadLeft(cells[i], widths[i]) : TextWidth.PadRight(cells[i], widths[i]));
            }
            else if (last)
            {
                builder.Append(right ? TextWidth.PadLeft(cells[i], widths[i]) : cells[i]);
            }
            else
            {
                builder.Append(right ? TextWidth.PadLeft(cells[i], widths[i]) : TextWidth.PadRight(cells[i], widths[i]));
            }
        }

        return builder.ToString();
    }

    private sealed record Column(string Header, bool RightAlign);
}
