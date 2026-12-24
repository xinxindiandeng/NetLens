namespace NetLens.WeChat.Tests;

using NetLens.Kernel.WeChat;
using NetLens.Modules.WeChat;
using Xunit;

/// <summary>微信流量侧解码项：Referer 归属（F313）、appmsg XML（F317）、包来源发现（F318）。</summary>
public sealed class MiniProgramTrafficDecodeTests
{
    [Fact]
    public void Referer_ParsesAppIdAndVersion()
    {
        var owner = MiniProgramReferer.TryParse("https://servicewechat.com/wx0123456789abcdef/12/page-frame.html");

        Assert.NotNull(owner);
        Assert.Equal("wx0123456789abcdef", owner.AppId);
        Assert.Equal(12, owner.Version);
        Assert.Equal("servicewechat.com", owner.Host);
    }

    [Fact]
    public void Referer_WithoutVersion_StillAttributes()
    {
        var owner = MiniProgramReferer.TryParse("https://servicewechat.com/wx0123456789abcdef/page-frame.html");

        Assert.NotNull(owner);
        Assert.Null(owner.Version);
    }

    [Theory]
    [InlineData("https://example.com/wx0123456789abcdef/12/page-frame.html")]
    [InlineData("https://servicewechat.com/not-an-appid/12/page-frame.html")]
    [InlineData("")]
    public void Referer_NonMiniProgram_ReturnsNull(string referer)
    {
        Assert.Null(MiniProgramReferer.TryParse(referer));
    }

    [Fact]
    public void AppMsg_DecodesStructuredFields()
    {
        const string xml = """
            <msg>
              <appmsg appid="wx0123456789abcdef">
                <title>标题</title>
                <des>摘要</des>
                <type>6</type>
                <url>https://example.com/a</url>
                <appattach><totallen>1024</totallen><fileext>pdf</fileext></appattach>
                <thumburl>https://example.com/t.png</thumburl>
                <sourcedisplayname>某公众号</sourcedisplayname>
              </appmsg>
              <fromusername>gh_1234</fromusername>
            </msg>
            """;

        var payload = AppMsgXmlDecoder.TryDecode(xml);

        Assert.NotNull(payload);
        Assert.Equal("标题", payload.Title);
        Assert.Equal("摘要", payload.Description);
        Assert.Equal(6, payload.Type);
        Assert.Equal("https://example.com/a", payload.Url);
        Assert.Equal("pdf", payload.FileExt);
        Assert.Equal(1024, payload.TotalBytes);
        Assert.Equal("某公众号", payload.AppName);
        Assert.Equal("wx0123456789abcdef", payload.AppId);
        Assert.Equal("gh_1234", payload.SourceName);
    }

    [Theory]
    [InlineData("<msg><title>没有 appmsg</title></msg>")]
    [InlineData("不是 xml")]
    [InlineData("<!DOCTYPE msg [<!ENTITY xxe SYSTEM \"file:///c:/windows/win.ini\">]><msg><appmsg><title>&xxe;</title></appmsg></msg>")]
    public void AppMsg_NotAppMsgOrUnsafe_ReturnsNull(string xml)
    {
        Assert.Null(AppMsgXmlDecoder.TryDecode(xml));
    }

    [Fact]
    public void AppMsg_EmptyAppMsg_ReturnsEmptyFields()
    {
        var payload = AppMsgXmlDecoder.TryDecode("<msg><appmsg></appmsg></msg>");

        Assert.NotNull(payload);
        Assert.Null(payload.Title);
        Assert.Equal(0, payload.Type);
    }

    [Fact]
    public void Discovery_FindsPackagesAndInfersAppId()
    {
        using var root = new TempRoot();
        var packageDirectory = Path.Combine(root.Path, "wx0123456789abcdef", "7");
        Directory.CreateDirectory(packageDirectory);
        var package = Path.Combine(packageDirectory, "pkg.wxapkg");
        File.WriteAllBytes(package, WxapkgFixture.BuildPlain(("app.js", "1"u8.ToArray())));
        var older = Path.Combine(root.Path, "wx0123456789abcdef", "6");
        Directory.CreateDirectory(older);
        var olderPackage = Path.Combine(older, "pkg.wxapkg");
        File.WriteAllBytes(olderPackage, WxapkgFixture.BuildPlain(("app.js", "1"u8.ToArray())));
        File.SetLastWriteTimeUtc(package, new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(olderPackage, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));

        var found = MiniProgramSourceDiscovery.Discover([root.Path], maxFiles: 10, CancellationToken.None);

        Assert.Equal(2, found.Count);
        Assert.Equal(7, found[0].Version);
        Assert.Equal("wx0123456789abcdef", found[0].AppId);
        Assert.Equal(WxapkgFormatKind.PlainWxapkg, found[0].Format);
        Assert.Equal(6, found[1].Version);
    }
}
