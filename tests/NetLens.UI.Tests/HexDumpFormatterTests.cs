namespace NetLens.UI.Tests;

using NetLens.UI;
using Xunit;

/// <summary>字节 Hex 转储格式化（纯函数）测试。</summary>
public sealed class HexDumpFormatterTests
{
    [Fact]
    public void Format_SingleLine_ShowsOffsetHexAndAscii()
    {
        var text = HexDumpFormatter.Format("47 45 54 20 2F");

        Assert.DoesNotContain("\n", text, StringComparison.Ordinal);
        Assert.StartsWith("00000000  ", text, StringComparison.Ordinal);
        Assert.Contains("47 45 54 20 2f", text, StringComparison.Ordinal);
        Assert.Contains("|GET /|", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Format_MultiLine_SplitsEvery16Bytes_AndMasksNonPrintable()
    {
        var bytes = new byte[17];
        bytes[0] = 0x00;
        bytes[1] = 0x7E;
        bytes[16] = 0x41;

        var text = HexDumpFormatter.Format(bytes);
        var lines = text.Split('\n');

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("00000000  ", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("00000010  ", lines[1], StringComparison.Ordinal);
        Assert.Contains("|.~", lines[0], StringComparison.Ordinal);
        Assert.Contains("|A|", lines[1], StringComparison.Ordinal);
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
}
