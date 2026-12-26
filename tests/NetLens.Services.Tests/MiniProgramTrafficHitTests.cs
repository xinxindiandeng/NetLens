namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Services.WeChat;
using Xunit;

/// <summary>
/// 小程序流量归属（F325）的判定规则：只认 <c>servicewechat.com</c> Referer、appid 过滤忽略大小写、
/// URL 拼接不重复 <c>?</c>、无 Referer 的请求不猜归属。
/// </summary>
public sealed class MiniProgramTrafficHitTests
{
    private const string AppId = "wx0123456789abcdef";
    private static readonly DateTimeOffset At = new(2026, 12, 26, 8, 30, 0, TimeSpan.Zero);

    [Fact]
    public void TryCreate_ServiceWechatReferer_BuildsHitWithAppIdVersionAndUrl()
    {
        var exchange = Build(
            referer: $"https://servicewechat.com/{AppId}/3/page-frame.html",
            path: "/api/user",
            query: "?a=1&b=2",
            statusCode: 201);

        var hit = MiniProgramTrafficHit.TryCreate(9, exchange, appId: null);

        Assert.NotNull(hit);
        Assert.Equal(9, hit.SessionId);
        Assert.Equal(exchange.Id, hit.ExchangeId);
        Assert.Equal(AppId, hit.AppId);
        Assert.Equal(3, hit.Version);
        Assert.Equal("GET", hit.Method);
        Assert.Equal("https://api.example.com/api/user?a=1&b=2", hit.Url);
        Assert.Equal(201, hit.StatusCode);
        Assert.Equal(At, hit.Timestamp);
    }

    [Fact]
    public void TryCreate_WithoutRefererOrForeignReferer_ReturnsNull()
    {
        Assert.Null(MiniProgramTrafficHit.TryCreate(1, Build(referer: null, path: "/a", query: string.Empty, statusCode: 200)));
        Assert.Null(MiniProgramTrafficHit.TryCreate(1, Build(referer: "https://example.com/page", path: "/a", query: string.Empty, statusCode: 200)));
    }

    [Fact]
    public void TryCreate_AppIdFilter_IsCaseInsensitiveAndRejectsOthers()
    {
        var exchange = Build(referer: $"https://servicewechat.com/{AppId}/1/page-frame.html", path: "/", query: string.Empty, statusCode: null);

        Assert.NotNull(MiniProgramTrafficHit.TryCreate(1, exchange, AppId.ToUpperInvariant()));
        Assert.Null(MiniProgramTrafficHit.TryCreate(1, exchange, "wxffffffffffffffff"));
    }

    [Fact]
    public void TryCreate_QueryWithoutLeadingMark_AddsQuestionMarkAndKeepsResponseOptional()
    {
        var exchange = Build(referer: $"https://servicewechat.com/{AppId}/page-frame.html", path: "/x", query: "k=v", statusCode: null);

        var hit = MiniProgramTrafficHit.TryCreate(1, exchange, appId: null);

        Assert.NotNull(hit);
        Assert.Equal("https://api.example.com/x?k=v", hit.Url);
        Assert.Null(hit.StatusCode);
        Assert.Null(hit.Version);
    }

    private static Exchange Build(string? referer, string path, string query, int? statusCode)
    {
        var headers = new HttpHeaders();
        if (referer is not null)
        {
            headers.Set("Referer", referer);
        }

        return new Exchange
        {
            Id = 42,
            Request = new HttpRequestData("GET", "https", "api.example.com", path, query, "HTTP/1.1", headers, BodyPayload.Empty, At),
            Response = statusCode is { } code
                ? new HttpResponseData(code, "OK", "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, At, IsComplete: true)
                : null,
            Timing = new ExchangeTiming(At),
        };
    }
}
