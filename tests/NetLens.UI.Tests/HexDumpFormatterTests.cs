namespace NetLens.UI.Tests;

using System.Text;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.UI;
using Xunit;

/// <summary>字节查看器转储（纯函数）测试：行格式、表头对齐、选区 → 字节映射。</summary>
public sealed class HexDumpFormatterTests
{
    [Fact]
    public void Format_SingleLine_ShowsLineNumberOffsetHexAndAscii()
    {
        var lines = HexDumpFormatter.Format("47 45 54 20 2F").Split('\n');

        // 两行表头（列名 + 字节序号标尺）+ 一行数据
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("行号", lines[0], StringComparison.Ordinal);
        Assert.Contains("文本（ASCII/UTF-8）", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("   1 00000000  ", lines[2], StringComparison.Ordinal);
        Assert.Contains("47 45 54 20 2f", lines[2], StringComparison.Ordinal);
        Assert.Contains("|GET /", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public void Format_MultiLine_SplitsEvery16Bytes_AndMasksNonPrintable()
    {
        var bytes = new byte[17];
        bytes[0] = 0x00;
        bytes[1] = 0x7E;
        bytes[16] = 0x41;

        var lines = HexDumpFormatter.Format(bytes).Split('\n');

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("   1 00000000  ", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("   2 00000010  ", lines[3], StringComparison.Ordinal);
        Assert.Contains("|·~", lines[2], StringComparison.Ordinal);
        Assert.Contains("|A", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public void Format_RulerAndHexColumn_AreAligned()
    {
        var bytes = new byte[16];
        bytes[0] = 0xAB;
        bytes[15] = 0xCD;
        var lines = HexDumpFormatter.Format(bytes).Split('\n');
        var ruler = lines[1];
        var row = lines[2];

        Assert.Equal(ruler.IndexOf("00", StringComparison.Ordinal), row.IndexOf("ab", StringComparison.Ordinal));
        Assert.Equal(ruler.IndexOf("0F", StringComparison.Ordinal), row.IndexOf("cd", StringComparison.Ordinal));
        Assert.Equal(ruler.Length, row.Length);
    }

    [Fact]
    public void TryMapSelection_MapsHexAndTextColumnsToSameBytes()
    {
        var dump = HexDumpFormatter.Build("47 45 54 20 2f");
        var lineStart = dump.Text.LastIndexOf('\n') + 1;

        var textColumn = dump.Text.IndexOf('|', lineStart) + 1;
        Assert.True(HexDumpFormatter.TryMapSelection(dump, textColumn, textColumn + 3, out var textOffset, out var textLength));
        Assert.Equal(0, textOffset);
        Assert.Equal(3, textLength);

        var hexColumn = dump.Text.IndexOf("54", lineStart, StringComparison.Ordinal);
        Assert.True(HexDumpFormatter.TryMapSelection(dump, hexColumn, hexColumn + 2, out var hexOffset, out var hexLength));
        Assert.Equal(2, hexOffset);
        Assert.Equal(1, hexLength);
    }

    [Fact]
    public void TryMapSelection_SecondRowOffsetsContinueFromFirstRow()
    {
        var dump = HexDumpFormatter.Build("47 45 54 20 2f 68 74 74 70 3a 2f 2f 61 2e 62 2f 21");
        var rowStart = dump.Text.LastIndexOf('\n') + 1;
        var textColumn = dump.Text.IndexOf('|', rowStart) + 1;
        Assert.True(HexDumpFormatter.TryMapSelection(dump, textColumn, textColumn + 1, out var offset, out var length));

        Assert.Equal(16, offset);
        Assert.Equal(1, length);
    }

    [Fact]
    public void Build_EightAndThirtyTwoBytesPerRow_ReformatRulerAndRows()
    {
        var bytes = Enumerable.Range(0, 40).Select(static i => (byte)i).ToArray();

        var eight = HexDumpFormatter.Format(bytes, 8).Split('\n');
        Assert.Equal(7, eight.Length); // 40 B / 8 = 5 行 + 2 行表头
        Assert.Contains("07", eight[1], StringComparison.Ordinal);
        Assert.DoesNotContain("08", eight[1], StringComparison.Ordinal);
        Assert.StartsWith("   5 00000020  ", eight[6], StringComparison.Ordinal);

        var thirtyTwo = HexDumpFormatter.Format(bytes, 32).Split('\n');
        Assert.Equal(4, thirtyTwo.Length); // 40 B / 32 = 2 行 + 2 行表头
        Assert.Contains("1F", thirtyTwo[1], StringComparison.Ordinal);
        Assert.StartsWith("   2 00000020  ", thirtyTwo[3], StringComparison.Ordinal);

        // 非法档位回落到 16
        Assert.Equal(HexDumpFormatter.Format(bytes), HexDumpFormatter.Format(bytes, 12));
    }

    [Fact]
    public void Find_LocatesHexAndTextQueries()
    {
        var dump = HexDumpFormatter.Build("47 45 54 20 2f 41 42 00 41 42 00 41 42");

        var hex = HexDumpFormatter.Find(dump, "41 42");
        Assert.Equal([5, 8, 11], hex.Offsets);
        Assert.Equal(2, hex.Length);
        Assert.False(hex.Truncated);

        var text = HexDumpFormatter.Find(dump, "GET");
        Assert.Equal([0], text.Offsets);
        Assert.Equal(3, text.Length);

        Assert.Empty(HexDumpFormatter.Find(dump, "zz").Offsets);
        Assert.Empty(HexDumpFormatter.Find(dump, "   ").Offsets);
        Assert.Empty(HexDumpFormatter.Find(null, "41").Offsets);
    }

    [Fact]
    public void Find_CapsHitsAtMaxHits()
    {
        var bytes = new byte[1200];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(i % 2 == 0 ? 0x41 : 0x42);
        }

        var capped = HexDumpFormatter.Find(HexDumpFormatter.Build(bytes), "4142");

        Assert.Equal(HexDumpFormatter.MaxHits, capped.Offsets.Count);
        Assert.True(capped.Truncated);
    }

    [Fact]
    public void TrySelectRange_RoundTripsWithSelectionMapping()
    {
        var dump = HexDumpFormatter.Build("47 45 54 20 2f");

        Assert.True(HexDumpFormatter.TrySelectRange(dump, 2, 3, out var start, out var end));
        Assert.True(HexDumpFormatter.TryMapSelection(dump, start, end, out var offset, out var length));
        Assert.Equal(2, offset);
        Assert.Equal(3, length);

        Assert.False(HexDumpFormatter.TrySelectRange(dump, 9, 1, out _, out _));
    }

    [Fact]
    public void Build_Encoding_SwitchesTextColumnAndHeader()
    {
        var bytes = Encoding.UTF8.GetBytes("你好"); // e4 bd a0 e5 a5 bd

        var utf8 = HexDumpFormatter.Format(bytes, 16, ByteTextEncoding.Utf8);
        Assert.Contains("文本（UTF-8）", utf8, StringComparison.Ordinal);
        Assert.Contains("|你  好", utf8, StringComparison.Ordinal); // 多字节占首列，续字节列为空

        var latin1 = HexDumpFormatter.Format(bytes, 16, ByteTextEncoding.Latin1);
        Assert.Contains("文本（Latin-1）", latin1, StringComparison.Ordinal);
        Assert.Contains("|ä½", latin1, StringComparison.Ordinal);
        Assert.DoesNotContain("你", latin1, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_AutoFallsBackToLatin1_AndMarksHeader()
    {
        var text = HexDumpFormatter.Format(new byte[] { 0xC3, 0x28 }, 16);

        Assert.Contains("文本（Latin-1 · 回退）", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_UpperCase_SwitchesHexCase()
    {
        var bytes = new byte[] { 0xAF, 0xBE };

        Assert.Contains("af be", HexDumpFormatter.Format(bytes), StringComparison.Ordinal);
        var upper = HexDumpFormatter.Format(bytes, 16, ByteTextEncoding.Auto, upperCase: true);
        Assert.Contains("AF BE", upper, StringComparison.Ordinal);
        Assert.DoesNotContain("af be", upper, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_OffsetBase_SwitchesOffsetColumnKeepsWidth()
    {
        var bytes = Enumerable.Range(0, 20).Select(static i => (byte)i).ToArray();

        var hex = HexDumpFormatter.Format(bytes).Split('\n');
        Assert.StartsWith("   2 00000010  ", hex[3], StringComparison.Ordinal);

        var dec = HexDumpFormatter.Format(bytes, 16, ByteTextEncoding.Auto, upperCase: false, offsetBase: 10).Split('\n');
        Assert.StartsWith("   2       16  ", dec[3], StringComparison.Ordinal);
        Assert.Equal(hex[3].Length, dec[3].Length); // 宽度不变，列不错位

        // 非法基数回落到 16
        Assert.Equal(HexDumpFormatter.Format(bytes), HexDumpFormatter.Format(bytes, 16, ByteTextEncoding.Auto, false, 8));
    }

    [Fact]
    public void Format_EmptyOrInvalid_ReturnsEmptyOrStopsAtBadToken()
    {
        Assert.Equal(string.Empty, HexDumpFormatter.Format((string?)null));
        Assert.Equal(string.Empty, HexDumpFormatter.Format("   "));
        Assert.Equal(string.Empty, HexDumpFormatter.Format("zz"));
        Assert.Equal(string.Empty, HexDumpFormatter.Format(ReadOnlySpan<byte>.Empty));

        var partial = HexDumpFormatter.Format("45 00 zz 11");
        Assert.Contains("45 00", partial, StringComparison.Ordinal);
        Assert.DoesNotContain("11", partial, StringComparison.Ordinal);

        Assert.Contains("45 00", HexDumpFormatter.Format("4500"), StringComparison.Ordinal);
    }

    [Fact]
    public void Band_SplitsHexColumnByRegion()
    {
        // 6 字节：链路 0–1、网络 2–3、应用 4–5（同一行内）
        var dump = HexDumpFormatter.Build(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF }, upperCase: true);
        var segments = HexDumpFormatter.Band(dump,
        [
            new ByteRegion(ByteRegionKind.Link, 0, 2),
            new ByteRegion(ByteRegionKind.Network, 2, 2),
            new ByteRegion(ByteRegionKind.App, 4, 2),
        ]);

        Assert.Equal(3, segments.Count);
        Assert.Equal("AA BB", dump.Text.Substring(segments[0].Start, segments[0].Length));
        Assert.Equal("CC DD", dump.Text.Substring(segments[1].Start, segments[1].Length));
        Assert.Equal("EE FF", dump.Text.Substring(segments[2].Start, segments[2].Length));
        Assert.Equal(ByteRegionKind.Network, segments[1].Kind);
    }

    [Fact]
    public void Band_ClipsToWindow_AndBreaksPerRow()
    {
        // 每行 8 字节：一只覆盖 0–11 的分区应切成两段（行尾不跨行合并）
        var dump = HexDumpFormatter.Build(Enumerable.Range(0, 16).Select(static i => (byte)i).ToArray(), bytesPerRow: 8, upperCase: true);
        var segments = HexDumpFormatter.Band(dump, [new ByteRegion(ByteRegionKind.App, -4, 16)]);

        Assert.Equal(2, segments.Count);
        Assert.Equal("00 01 02 03 04 05 06 07", dump.Text.Substring(segments[0].Start, segments[0].Length));
        Assert.Equal("08 09 0A 0B", dump.Text.Substring(segments[1].Start, segments[1].Length));

        // 空转储 / 无分区时不着色
        Assert.Empty(HexDumpFormatter.Band(dump, []));
        Assert.Empty(HexDumpFormatter.Band(null, [new ByteRegion(ByteRegionKind.App, 0, 4)]));
    }

    [Fact]
    public void Band_TextColumn_MatchesHexRegions_AndLeavesRowPadding()
    {
        // 文本列与 Hex 列同分区：6 字节 "GET /H" 分链路 0–2 / 应用 3–5，每行 16 字节 → 行尾 padding 不得染色
        var dump = HexDumpFormatter.Build("47 45 54 20 2F 48", upperCase: true);
        var regions = new[]
        {
            new ByteRegion(ByteRegionKind.Link, 0, 3),
            new ByteRegion(ByteRegionKind.App, 3, 3),
        };

        var text = HexDumpFormatter.Band(dump, regions, textColumn: true);
        Assert.Equal(2, text.Count);
        Assert.Equal("GET", dump.Text.Substring(text[0].Start, text[0].Length));
        Assert.Equal(" /H", dump.Text.Substring(text[1].Start, text[1].Length));
        Assert.Equal(ByteRegionKind.Link, text[0].Kind);
        Assert.Equal(dump.BodyStart + dump.TextStart + 3, text[1].Start); // 每字节 1 字符，紧邻
        Assert.True(text[1].Start + text[1].Length <= dump.BodyStart + dump.TextStart + 6);

        // Hex 列不受影响（每字节 2 字符）
        var hex = HexDumpFormatter.Band(dump, regions);
        Assert.Equal("47 45 54", dump.Text.Substring(hex[0].Start, hex[0].Length));
        Assert.Equal("20 2F 48", dump.Text.Substring(hex[1].Start, hex[1].Length));
    }

    [Fact]
    public void Marks_CoverNotedBytesInBothColumns_AndBreakPerRow()
    {
        // §24.2（11）行内标记：备注覆盖第 2–3 字节，Hex 列 "54 20" 与文本列 "T " 各出一段
        var dump = HexDumpFormatter.Build("47 45 54 20 2F 48", upperCase: true);
        var hex = HexDumpFormatter.Marks(dump, [new ByteRange(2, 2)]);
        Assert.Single(hex);
        Assert.Equal("54 20", dump.Text.Substring(hex[0].Start, hex[0].Length));

        var text = HexDumpFormatter.Marks(dump, [new ByteRange(2, 2)], textColumn: true);
        Assert.Single(text);
        Assert.Equal("T ", dump.Text.Substring(text[0].Start, text[0].Length));

        // 跨行按行断开（不把行尾留白一起标记）；空备注 / 空转储不出标记
        var wide = HexDumpFormatter.Build(Enumerable.Range(0, 16).Select(static i => (byte)i).ToArray(), bytesPerRow: 8);
        Assert.Equal(2, HexDumpFormatter.Marks(wide, [new ByteRange(6, 4)]).Count);
        Assert.Empty(HexDumpFormatter.Marks(dump, []));
        Assert.Empty(HexDumpFormatter.Marks(null, [new ByteRange(0, 1)]));
    }

    [Fact]
    public void TryByteAt_MapsHexAndTextColumns_AndRejectsHeadersAndPadding()
    {
        // 6 字节 "GET /H" 单行：Hex 列与文本列都命中同一字节；表头 / 行号列 / 文本列留白不命中
        var dump = HexDumpFormatter.Build("47 45 54 20 2F 48", upperCase: true);

        Assert.False(HexDumpFormatter.TryByteAt(dump, 0, out _));
        Assert.False(HexDumpFormatter.TryByteAt(dump, dump.BodyStart + 1, out _));

        Assert.True(HexDumpFormatter.TryByteAt(dump, dump.BodyStart + dump.PrefixWidth, out var first));
        Assert.Equal(0, first);
        Assert.True(HexDumpFormatter.TryByteAt(dump, dump.BodyStart + dump.TextStart + 4, out var fromText));
        Assert.Equal(4, fromText);
        Assert.Equal(0x2F, dump.Bytes[fromText]);

        // 文本列第 6 个字符起是行尾竖线 / 每行留白，不属于任何字节
        Assert.False(HexDumpFormatter.TryByteAt(dump, dump.BodyStart + dump.TextStart + 6, out _));
    }
}
