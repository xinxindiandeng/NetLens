namespace NetLens.UI.Tests;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.UI;
using Xunit;

/// <summary>字节查看器虚拟化布局（纯函数）测试：行数、可见视口裁剪、指针命中、样式片段切分。</summary>
public sealed class HexViewLayoutTests
{
    private const double CharWidth = 6.0;
    private const double LineHeight = 16.0;

    [Fact]
    public void RowCount_And_TotalLines_FollowBytesPerRow()
    {
        var dump = HexDumpFormatter.Build(new byte[40], 16);
        Assert.Equal(3, HexViewLayout.RowCount(dump));
        Assert.Equal(5, HexViewLayout.TotalLines(dump));

        var big = HexDumpFormatter.Build(new byte[4096], 16);
        Assert.Equal(256, HexViewLayout.RowCount(big));
        Assert.Equal(258, HexViewLayout.TotalLines(big));

        var wide = HexDumpFormatter.Build(new byte[4096], 32);
        Assert.Equal(128, HexViewLayout.RowCount(wide));
        Assert.Equal(130, HexViewLayout.TotalLines(wide));

        Assert.Equal(0, HexViewLayout.RowCount(null));
        Assert.Equal(0, HexViewLayout.TotalLines(HexDumpFormatter.Build(Array.Empty<byte>())));
    }

    [Fact]
    public void VisibleLines_OnlyCoversViewportRows()
    {
        var dump = HexDumpFormatter.Build(new byte[4096], 16);
        var total = HexViewLayout.TotalLines(dump);
        var (first, last) = HexViewLayout.VisibleLines(1600, 1800, LineHeight, total);

        Assert.Equal(100, first);
        Assert.Equal(112, last);
        Assert.Equal(13, last - first + 1);
        Assert.True(last - first + 1 <= ((int)Math.Ceiling(200 / LineHeight)) + 1);
        Assert.True(last - first + 1 < total / 10);

        // 空内容 / 空视口不渲染任何行
        Assert.Equal((1, 0), HexViewLayout.VisibleLines(0, 100, LineHeight, 0));
        Assert.Equal((1, 0), HexViewLayout.VisibleLines(100, 100, LineHeight, 10));

        // 滚到底部时最后一行完整可见
        var (_, tail) = HexViewLayout.VisibleLines(0, total * LineHeight, LineHeight, total);
        Assert.Equal(total - 1, tail);
    }

    [Fact]
    public void LineText_ReturnsHeadersAndRows()
    {
        var dump = HexDumpFormatter.Build("47 45 54 20 2F");

        Assert.StartsWith("行号", HexViewLayout.LineText(dump, 0), StringComparison.Ordinal);
        Assert.Contains("00 01", HexViewLayout.LineText(dump, 1), StringComparison.Ordinal);
        Assert.StartsWith("   1 00000000  ", HexViewLayout.LineText(dump, 2), StringComparison.Ordinal);
        Assert.Equal(dump.RowLength, HexViewLayout.LineText(dump, 2).Length);
        Assert.Equal(string.Empty, HexViewLayout.LineText(dump, 3));

        Assert.Equal(dump.BodyStart, HexViewLayout.LineCharStart(dump, 2));
        Assert.Equal(-1, HexViewLayout.LineCharStart(dump, 0));
    }

    [Fact]
    public void ByteAt_MapsHexAndTextColumnsToSameByte()
    {
        var bytes = new byte[32];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)i;
        }

        var dump = HexDumpFormatter.Build(bytes);
        // 第 2 行（数据行 1）第 5 字节 = 偏移 21
        var hexX = ((dump.PrefixWidth + (5 * 3)) * CharWidth) + 0.5;
        var textX = ((dump.TextStart + 5) * CharWidth) + 0.5;
        var y = ((HexViewLayout.HeaderLines + 1) * LineHeight) + 4;

        Assert.True(HexViewLayout.ByteAt(dump, hexX, y, CharWidth, LineHeight, out var hexIndex));
        Assert.True(HexViewLayout.ByteAt(dump, textX, y, CharWidth, LineHeight, out var textIndex));
        Assert.Equal(21, hexIndex);
        Assert.Equal(21, textIndex);

        // 表头 / 行号列 / 行尾竖线不命中
        Assert.False(HexViewLayout.ByteAt(dump, hexX, 4, CharWidth, LineHeight, out _));
        Assert.False(HexViewLayout.ByteAt(dump, 2 * CharWidth, y, CharWidth, LineHeight, out _));
        Assert.False(HexViewLayout.ByteAt(dump, ((dump.TextStart + dump.BytesPerRow) * CharWidth) + 0.5, y, CharWidth, LineHeight, out _));
        Assert.False(HexViewLayout.ByteAt(null, hexX, y, CharWidth, LineHeight, out _));
    }

    [Fact]
    public void CharIndexAt_ClampsToRowAndLastRow()
    {
        var dump = HexDumpFormatter.Build(new byte[20]);
        var firstRowY = (HexViewLayout.HeaderLines * LineHeight) + 1;

        Assert.Equal(dump.BodyStart, HexViewLayout.CharIndexAt(dump, -10, firstRowY, CharWidth, LineHeight));
        Assert.Equal(
            dump.BodyStart + dump.RowLength,
            HexViewLayout.CharIndexAt(dump, 10000, firstRowY, CharWidth, LineHeight));
        Assert.Equal(
            dump.BodyStart + dump.RowLength + 1,
            HexViewLayout.CharIndexAt(dump, 0, 10000, CharWidth, LineHeight));
        Assert.Equal(-1, HexViewLayout.CharIndexAt(dump, 10, 4, CharWidth, LineHeight));
        Assert.Equal(-1, HexViewLayout.CharIndexAt(null, 10, 40, CharWidth, LineHeight));
    }

    [Fact]
    public void Order_And_OffsetForRow()
    {
        Assert.Equal((3, 9), HexViewLayout.Order(9, 3));
        Assert.Equal((3, 9), HexViewLayout.Order(3, 9));
        Assert.Equal(32.0, HexViewLayout.OffsetForRow(0, LineHeight));
        Assert.Equal(48.0, HexViewLayout.OffsetForRow(1, LineHeight));
        Assert.Equal(32.0, HexViewLayout.OffsetForRow(-5, LineHeight));
    }

    [Fact]
    public void BuildRuns_SplitsBandsMarksAndSelection()
    {
        var bytes = new byte[16];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)i;
        }

        var dump = HexDumpFormatter.Build(bytes);
        const int line = 2;
        var lineStart = HexViewLayout.LineCharStart(dump, line);
        var lineText = HexViewLayout.LineText(dump, line);
        ByteRegion[] regions = [new(ByteRegionKind.Network, 0, 4), new(ByteRegionKind.App, 6, 2)];
        var bands = HexDumpFormatter.Band(dump, regions)
            .Concat(HexDumpFormatter.Band(dump, regions, textColumn: true))
            .OrderBy(static segment => segment.Start)
            .ToList();
        ByteRange[] noteRanges = [new(2, 2)];
        var marks = HexDumpFormatter.Marks(dump, noteRanges)
            .Concat(HexDumpFormatter.Marks(dump, noteRanges, textColumn: true))
            .OrderBy(static mark => mark.Start)
            .ToList();
        Assert.True(HexDumpFormatter.TrySelectRange(dump, 4, 2, out var selStart, out var selEnd));

        var runs = HexViewLayout.BuildRuns(lineStart, lineText.Length, bands, marks, selStart, selEnd);

        Assert.Equal(lineStart, runs[0].Start);
        Assert.Equal(lineStart + lineText.Length, runs[^1].Start + runs[^1].Length);
        for (var i = 1; i < runs.Count; i++)
        {
            Assert.Equal(runs[i - 1].Start + runs[i - 1].Length, runs[i].Start);
        }

        // 字节 2 的 Hex 槽：既在 Network 色带内，又有备注下划线
        var byte2 = lineStart + dump.PrefixWidth + (2 * 3);
        var run2 = runs.Single(run => run.Start <= byte2 && byte2 < run.Start + run.Length);
        Assert.Equal(ByteRegionKind.Network, run2.Band);
        Assert.True(run2.Noted);
        Assert.False(run2.Selected);

        // 字节 4 的 Hex 槽：在选区内、无色带
        var byte4 = lineStart + dump.PrefixWidth + (4 * 3);
        var selRun = runs.Single(run => run.Start <= byte4 && byte4 < run.Start + run.Length);
        Assert.True(selRun.Selected);
        Assert.Null(selRun.Band);

        // 文本列同样着色（同一字节在文本列的格位）
        var textByte6 = lineStart + dump.TextStart + 6;
        var textRun = runs.Single(run => run.Start <= textByte6 && textByte6 < run.Start + run.Length);
        Assert.Equal(ByteRegionKind.App, textRun.Band);
    }

    [Fact]
    public void BuildRuns_NoOverlays_ReturnsSingleRun()
    {
        var dump = HexDumpFormatter.Build(new byte[16]);
        var lineStart = HexViewLayout.LineCharStart(dump, 2);
        var lineText = HexViewLayout.LineText(dump, 2);

        var run = Assert.Single(HexViewLayout.BuildRuns(lineStart, lineText.Length, null, null, 0, 0));

        Assert.Equal(lineStart, run.Start);
        Assert.Equal(lineText.Length, run.Length);
        Assert.Null(run.Band);
        Assert.False(run.Noted);
        Assert.False(run.Selected);
        Assert.Empty(HexViewLayout.BuildRuns(lineStart, 0, null, null, 0, 0));
    }

    [Fact]
    public void ContentWidth_UsesWidestLine_AndDisplayWidthCountsCjkAsTwo()
    {
        Assert.Equal(2, HexViewLayout.DisplayWidth("中"));
        Assert.Equal(1, HexViewLayout.DisplayWidth("A"));
        Assert.Equal(0, HexViewLayout.DisplayWidth(string.Empty));

        var dump = HexDumpFormatter.Build(new byte[4]);
        var widest = Math.Max(dump.RowLength, HexViewLayout.DisplayWidth(HexViewLayout.LineText(dump, 0)));
        Assert.Equal(widest * 7.0, HexViewLayout.ContentWidth(dump, null, 7.0));
        Assert.Equal(6 * 7.0, HexViewLayout.ContentWidth(null, "abcd\nabcdef", 7.0));
        Assert.Equal(0, HexViewLayout.ContentWidth(null, null, 7.0));
    }

    [Fact]
    public void ContentHeight_And_MessageLines()
    {
        Assert.Equal(2, HexViewLayout.MessageLines("（读取失败）\n原因"));
        Assert.Equal(0, HexViewLayout.MessageLines(string.Empty));
        Assert.Equal(64.0, HexViewLayout.ContentHeight(4, LineHeight));
        Assert.Equal(0.0, HexViewLayout.ContentHeight(-1, LineHeight));
    }

    [Fact]
    public void FitBytesPerRow_PicksWidestFittingColumns()
    {
        // 行宽与转储实际行宽一致（4 位行号 + 偏移 + Hex + 文本列 + 行尾竖线）
        Assert.Equal(HexDumpFormatter.Build(new byte[32], 8).RowLength, HexViewLayout.RowChars(8));
        Assert.Equal(HexDumpFormatter.Build(new byte[32], 16).RowLength, HexViewLayout.RowChars(16));
        Assert.Equal(HexDumpFormatter.Build(new byte[32], 32).RowLength, HexViewLayout.RowChars(32));

        const double charWidth = 6.0;
        Assert.Equal(32, HexViewLayout.FitBytesPerRow(HexViewLayout.RowChars(32) * charWidth, charWidth));
        Assert.Equal(16, HexViewLayout.FitBytesPerRow(HexViewLayout.RowChars(16) * charWidth, charWidth));
        Assert.Equal(8, HexViewLayout.FitBytesPerRow((HexViewLayout.RowChars(16) * charWidth) - 1, charWidth));
        Assert.Equal(8, HexViewLayout.FitBytesPerRow(200, charWidth));
        Assert.Equal(8, HexViewLayout.FitBytesPerRow(0, charWidth));
        Assert.Equal(8, HexViewLayout.FitBytesPerRow(500, 0));
    }
}
