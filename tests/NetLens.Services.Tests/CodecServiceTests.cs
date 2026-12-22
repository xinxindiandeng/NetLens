namespace NetLens.Services.Tests;

using NetLens.Services.Codec;
using Xunit;

/// <summary><see cref="CodecService"/> 服务行为：目录清单、单次编解码、链式解码与行级 Diff 委托。</summary>
public sealed class CodecServiceTests
{
    [Fact]
    public void Catalog_ExposesBuiltInCodecs_WithConsistentCountAndDescription()
    {
        var service = new CodecService();

        Assert.Equal(7, service.ListCodecs().Count);
        Assert.Equal(7, service.CodecCount);
        Assert.StartsWith("7 个编解码器：", service.Describe(), StringComparison.Ordinal);
        Assert.Contains("base64", service.Describe(), StringComparison.Ordinal);
        var found = service.Find("  base64 ");
        Assert.NotNull(found);
        Assert.Equal("base64", found.Id);
        Assert.Null(service.Find("   "));
        Assert.Null(service.Find("missing"));
    }

    [Fact]
    public void EncodeAndDecode_RoundTripsBase64AndHex()
    {
        var service = new CodecService();

        Assert.Equal("aGVsbG8=", service.Encode("base64", "hello"));
        Assert.Equal("hello", service.Decode("base64", "aGVsbG8="));
        Assert.Equal("68 65 6C 6C 6F", service.Encode("hex", "hello"));
        Assert.Equal("hello", service.Decode("hex", "68 65 6c 6c 6f"));
        Assert.Equal("aGVsbG8=", service.ReEncode("base64", "hello", encode: true));
        Assert.Equal("hello", service.ReEncode("base64", "aGVsbG8=", encode: false));
    }

    [Fact]
    public void InvalidInput_ThrowsFormatExceptionWithReason()
    {
        var service = new CodecService();

        var unknown = Assert.Throws<FormatException>(() => service.Decode("nope", "x"));
        Assert.Contains("未知解码器", unknown.Message, StringComparison.Ordinal);

        var empty = Assert.Throws<FormatException>(() => service.Encode("base64", string.Empty));
        Assert.Contains("请先输入", empty.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DecodeChain_AppliesCodecsInOrder_AndReportsStepMetadata()
    {
        var service = new CodecService();
        // "a b" → url 编码 "a%20b" → base64 "YSUyMGI="；链式解码逆序还原。
        var result = service.DecodeChain(["base64", "url"], "YSUyMGI=");

        Assert.Equal("a b", result.FinalOutput);
        Assert.Equal(2, result.Steps.Count);
        Assert.Equal("base64", result.Steps[0].CodecId);
        Assert.Equal("a%20b", result.Steps[0].Output);
        Assert.Equal(8, result.Steps[0].InputLength);
        Assert.Equal(5, result.Steps[0].OutputLength);
        Assert.Equal("url", result.Steps[1].CodecId);
        Assert.Equal("a b", result.Steps[1].Output);
    }

    [Fact]
    public void DecodeChain_EmptyOrBrokenStep_ThrowsWithStepIndex()
    {
        var service = new CodecService();

        var empty = Assert.Throws<FormatException>(() => service.DecodeChain([], "x"));
        Assert.Contains("至少选择一个解码器", empty.Message, StringComparison.Ordinal);

        var broken = Assert.Throws<FormatException>(() => service.DecodeChain(["base64", "nope"], "YSUyMGI="));
        Assert.Contains("第 2 步（nope）失败", broken.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_DelegatesToLineDiff()
    {
        var service = new CodecService();

        var result = service.Diff("a\nb", "a\nc");

        Assert.False(result.Identical);
        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.Removed);
        var unified = result.UnifiedText(hideEqual: true);
        Assert.Contains("- b", unified, StringComparison.Ordinal);
        Assert.Contains("+ c", unified, StringComparison.Ordinal);
    }
}
