namespace NetLens.Services.Tests;

using NetLens.Services.Toolbox;
using Xunit;

/// <summary>解码器目录与测试台自检（内置 7 个可逆编解码器；失败给出中文原因与位置）。</summary>
public sealed class DecoderCatalogTests
{
    [Fact]
    public void Catalog_ListsBuiltInReversibleDecoders()
    {
        Assert.Equal(7, DecoderCatalog.All.Count);
        Assert.Equal(7, DecoderCatalog.All.Select(static decoder => decoder.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(DecoderCatalog.All, static decoder =>
        {
            Assert.True(decoder.CanEncode);
            Assert.True(decoder.CanDecode);
            Assert.False(string.IsNullOrWhiteSpace(decoder.Name));
            Assert.False(string.IsNullOrWhiteSpace(decoder.Description));
        });

        Assert.Equal("base64", DecoderCatalog.Find("BASE64")!.Id);
        Assert.Null(DecoderCatalog.Find("nope"));
        Assert.Null(DecoderCatalog.Find(string.Empty));
    }

    [Fact]
    public void Base64_AndBase64Url_RoundTrip()
    {
        Assert.Equal("aGVsbG8=", DecoderTestBench.Encode("base64", "hello"));
        Assert.Equal("hello", DecoderTestBench.Decode("base64", "aGVsbG8="));
        Assert.Equal("hello", DecoderTestBench.Decode("base64", " aGVs\nbG8 "));

        var unicode = "中文 ✓";
        var encoded = DecoderTestBench.Encode("base64", unicode);
        Assert.Equal(unicode, DecoderTestBench.Decode("base64", encoded));

        Assert.Equal("aGVsbG8", DecoderTestBench.Encode("base64url", "hello"));
        Assert.Equal("hello", DecoderTestBench.Decode("base64url", "aGVsbG8"));
        var binary = DecoderTestBench.Encode("base64url", "??>>");
        Assert.Equal("??>>", DecoderTestBench.Decode("base64url", binary));

        var badChar = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("base64", "aGVs!G8="));
        Assert.Contains("第 5 个字符", badChar.Message, StringComparison.Ordinal);
        Assert.Contains("不是 Base64 合法字符", badChar.Message, StringComparison.Ordinal);
        var badPadding = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("base64", "aG=sbG8"));
        Assert.Contains("'=' 只能出现在末尾", badPadding.Message, StringComparison.Ordinal);
        var badLength = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("base64", "a"));
        Assert.Contains("除以 4 余 1", badLength.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Hex_AndUrl_RoundTrip_AndReportOffsets()
    {
        Assert.Equal("48 65 6C 6C 6F", DecoderTestBench.Encode("hex", "Hello"));
        Assert.Equal("Hello", DecoderTestBench.Decode("hex", "48 65 6C 6C 6F"));
        Assert.Equal("非 UTF-8 字节（2 B）：FF FE", DecoderTestBench.Decode("hex", "fffe"));

        var badHex = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("hex", "4Z"));
        Assert.Contains("第 2 个字符", badHex.Message, StringComparison.Ordinal);
        var oddHex = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("hex", "ABC"));
        Assert.Contains("必须是偶数", oddHex.Message, StringComparison.Ordinal);

        Assert.Equal("%E4%B8%AD%E6%96%87%20a", DecoderTestBench.Encode("url", "中文 a"));
        Assert.Equal("中文 a", DecoderTestBench.Decode("url", "%E4%B8%AD%E6%96%87%20a"));
        var badPercent = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("url", "a%2G"));
        Assert.Contains("第 2 个字符", badPercent.Message, StringComparison.Ordinal);
        Assert.Contains("不是合法十六进制", badPercent.Message, StringComparison.Ordinal);
        var shortPercent = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("url", "abc%"));
        Assert.Contains("需要两位十六进制", shortPercent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unicode_Html_AndRot13_RoundTrip()
    {
        var unicode = DecoderTestBench.Encode("unicode", "中\\A");
        Assert.Equal("\\u4E2D\\\\A", unicode);
        Assert.Equal("中\\A", DecoderTestBench.Decode("unicode", unicode));
        Assert.Equal("Hello", DecoderTestBench.Decode("unicode", "\\u0048ello"));
        var badUnicode = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("unicode", "a\\u12"));
        Assert.Contains("第 2 个字符", badUnicode.Message, StringComparison.Ordinal);
        Assert.Contains("需要 4 位十六进制", badUnicode.Message, StringComparison.Ordinal);

        var html = DecoderTestBench.Encode("html", "<a href=\"x\">A & 'B'</a>");
        Assert.Equal("&lt;a href=&quot;x&quot;&gt;A &amp; &#39;B&#39;&lt;/a&gt;", html);
        Assert.Equal("<a href=\"x\">A & 'B'</a>", DecoderTestBench.Decode("html", html));
        Assert.Equal("A中B", DecoderTestBench.Decode("html", "A&#x4E2D;B"));
        Assert.Equal("A\u00A0B", DecoderTestBench.Decode("html", "A&nbsp;B"));
        Assert.Equal("AT&T", DecoderTestBench.Decode("html", "AT&T"));
        var badEntity = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("html", "&#x110000;"));
        Assert.Contains("无效的 HTML 字符引用", badEntity.Message, StringComparison.Ordinal);

        Assert.Equal("Uryyb", DecoderTestBench.Encode("rot13", "Hello"));
        Assert.Equal("Hello", DecoderTestBench.Decode("rot13", "Uryyb"));
        Assert.Equal("123!", DecoderTestBench.Decode("rot13", "123!"));
    }

    [Fact]
    public void TestBench_RejectsUnknownDecoderAndEmptyInput()
    {
        var unknown = Assert.Throws<FormatException>(() => DecoderTestBench.Decode("nope", "x"));
        Assert.Contains("未知解码器", unknown.Message, StringComparison.Ordinal);

        var empty = Assert.Throws<FormatException>(() => DecoderTestBench.Encode("base64", string.Empty));
        Assert.Contains("请先输入要处理的内容", empty.Message, StringComparison.Ordinal);
    }
}
