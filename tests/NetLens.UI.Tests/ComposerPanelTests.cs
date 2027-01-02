namespace NetLens.UI.Tests;

using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>发送器面板表单校验（§26.4.5 / §26.4.6）：HTTP 请求构造与 TCP/UDP 发送草稿。</summary>
public sealed class ComposerPanelTests
{
    [Fact]
    public void SpecCatalog_CoversTwoComposerPanels()
    {
        Assert.False(ComposerSpec.For("composer")!.Http);
        Assert.True(ComposerSpec.For("http-composer")!.Http);
        Assert.Null(ComposerSpec.For("stats"));
    }

    [Fact]
    public void Http_BuildsRequestWithHostPathQueryAndHeaders()
    {
        var ok = ComposerInput.TryBuildHttp(
            "post",
            "http://example.com:8080/api/list?page=2",
            "X-Trace: abc\nContent-Type: application/json",
            "{\"a\":1}",
            out var request,
            out var error);

        Assert.True(ok);
        Assert.Null(error);
        var built = request!;
        Assert.Equal("POST", built.Method);
        Assert.Equal("example.com:8080", built.Host);
        Assert.Equal("/api/list", built.Path);
        Assert.Equal("?page=2", built.QueryString);
        Assert.Equal("abc", built.Headers.Get("x-trace"));
        Assert.Equal("application/json", built.Body.ContentType);
        Assert.Equal(7, built.Body.RawLength);
    }

    [Fact]
    public void Http_RejectsHttpsAndBadHeader()
    {
        Assert.False(ComposerInput.TryBuildHttp("GET", "https://example.com/", null, null, out _, out var schemeError));
        Assert.Contains("明文 http", schemeError!, StringComparison.Ordinal);

        Assert.False(ComposerInput.TryBuildHttp("GET", "http://example.com/", "没有冒号的头", null, out _, out var headerError));
        Assert.Contains("Name: Value", headerError!, StringComparison.Ordinal);
    }

    [Fact]
    public void RepeatAndInterval_ParseDefaultsAndRejectsOutOfRange()
    {
        Assert.True(ComposerInput.TryParseRepeatAndInterval(null, null, out var repeat, out var interval, out var error));
        Assert.Null(error);
        Assert.Equal(1, repeat);
        Assert.Equal(TimeSpan.Zero, interval);

        Assert.True(ComposerInput.TryParseRepeatAndInterval(" 5 ", " 250 ", out repeat, out interval, out error));
        Assert.Equal(5, repeat);
        Assert.Equal(TimeSpan.FromMilliseconds(250), interval);

        Assert.False(ComposerInput.TryParseRepeatAndInterval("0", null, out _, out _, out var repeatError));
        Assert.Contains("1–1000", repeatError!, StringComparison.Ordinal);
        Assert.False(ComposerInput.TryParseRepeatAndInterval(null, "600001", out _, out _, out var intervalError));
        Assert.Contains("0–600000", intervalError!, StringComparison.Ordinal);
        Assert.False(ComposerInput.TryParseRepeatAndInterval("x", null, out _, out _, out var intError));
        Assert.Contains("需要整数", intError!, StringComparison.Ordinal);
    }

    [Fact]
    public void Draft_ParsesUdpTargetAndHexPayload()
    {
        var ok = ComposerInput.TryBuildDraft("udp", "[::1]:9000", "48 65-6c6c6f", "3", "20", out var draft, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(SendTransport.Udp, draft!.Transport);
        Assert.Equal("::1", draft.Host);
        Assert.Equal(9000, draft.Port);
        Assert.Equal("Hello", System.Text.Encoding.ASCII.GetString(draft.Payload));
        Assert.Equal(3, draft.RepeatCount);
        Assert.Equal(TimeSpan.FromMilliseconds(20), draft.Interval);
    }

    [Fact]
    public void Draft_RejectsInvalidTransportTargetHexAndRepeat()
    {
        Assert.False(ComposerInput.TryBuildDraft("ICMP", "127.0.0.1:80", "00", null, null, out _, out var transportError));
        Assert.Contains("TCP / UDP", transportError!, StringComparison.Ordinal);

        Assert.False(ComposerInput.TryBuildDraft("TCP", "127.0.0.1", "00", null, null, out _, out var targetError));
        Assert.Contains("host:port", targetError!, StringComparison.Ordinal);

        Assert.False(ComposerInput.TryBuildDraft("TCP", "127.0.0.1:80", "zz", null, null, out _, out var hexError));
        Assert.Contains("Hex", hexError!, StringComparison.Ordinal);

        Assert.False(ComposerInput.TryBuildDraft("TCP", "127.0.0.1:80", "00", "1001", null, out _, out var repeatError));
        Assert.Contains("1–1000", repeatError!, StringComparison.Ordinal);
    }
}
