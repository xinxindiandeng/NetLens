namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class HexPatternTests
{
    [Fact]
    public void Parse_WithWildcards_MatchesExpectedOffsets()
    {
        var pattern = HexPattern.Parse("AA 55 ?? ?? 01");
        ReadOnlySpan<byte> hit = [0xAA, 0x55, 0x00, 0xFF, 0x01];
        ReadOnlySpan<byte> miss = [0xAA, 0x55, 0x00, 0xFF, 0x02];
        Assert.True(pattern.Matches(hit));
        Assert.False(pattern.Matches(miss));
    }

    [Fact]
    public void IndexOf_FindsFirstOccurrence()
    {
        var pattern = HexPattern.Parse("DE AD");
        ReadOnlySpan<byte> data = [0x00, 0xDE, 0xAD, 0x00, 0xDE, 0xAD];
        Assert.Equal(1, pattern.IndexOf(data));
        Assert.Equal(-1, pattern.IndexOf(new byte[] { 0x00, 0x01 }));
    }

    [Fact]
    public void Parse_InvalidToken_ThrowsValidation()
    {
        var ex = Assert.Throws<NetLensException>(() => HexPattern.Parse("ZZ"));
        Assert.Equal("kernel.hex_pattern.invalid", ex.Code);
        Assert.Equal(ErrorKind.Validation, ex.Error.Kind);
    }
}
