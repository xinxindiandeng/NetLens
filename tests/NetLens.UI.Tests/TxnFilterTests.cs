namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>应用 / Web 工作台事务过滤表达式（TxnFilter）纯函数测试。</summary>
public sealed class TxnFilterTests
{
    [Fact]
    public void TryCompile_AcceptsEmpty_AndRejectsPacketLevelOrMalformedSyntax()
    {
        Assert.True(TxnFilter.TryCompile(null, out var empty));
        Assert.True(empty.IsEmpty);
        Assert.True(TxnFilter.TryCompile("   ", out var blank));
        Assert.True(blank.IsEmpty);

        // 包级字段与非法语法交回显示过滤器路径，不能被事务语法误吞
        Assert.False(TxnFilter.TryCompile("tcp.port == 80", out _));
        Assert.False(TxnFilter.TryCompile("method == GET && tcp.port == 80", out _));
        Assert.False(TxnFilter.TryCompile("((((", out _));
        Assert.False(TxnFilter.TryCompile("unknownfield == 1", out _));
        Assert.False(TxnFilter.TryCompile("len >= abc", out _));
    }

    [Fact]
    public void Apply_MatchesMethodHostStatusPidLenAndProtocolKeywords()
    {
        var get = Row(1, "GET", "example.com", "blocked", 7312, 1200, ProtocolId.Http1, "http", "clear");
        var post = Row(2, "POST", "api.weixin.qq.com", "pass", 100, 300, ProtocolId.Http2, "http", "clear");
        var tls = Row(3, "—", "github.com", "pass", 7312, 900, ProtocolId.Tls, "tls", "tunnel");

        Assert.Equal(new[] { get }, Filter("method == GET", get, post, tls));
        Assert.Equal(new[] { post }, Filter("method == POST", get, post, tls));
        Assert.Equal(new[] { post }, Filter("host contains WEIXIN", get, post, tls));
        Assert.Equal(new[] { get }, Filter("status == blocked", get, post, tls));
        Assert.Equal(new[] { post }, Filter("status != blocked", post));
        Assert.Equal(new[] { get, tls }, Filter("pid == 7312", get, post, tls));
        Assert.Equal(new[] { get }, Filter("len >= 1000", get, post, tls));
        Assert.Equal(new[] { post }, Filter("len < 1000", post));
        Assert.Equal(new[] { post }, Filter("method == POST && host contains api.weixin.qq.com && len < 1000", get, post, tls));
        Assert.Equal(new[] { get, post }, Filter("http", get, post, tls));
        Assert.Equal(new[] { tls }, Filter("tunnel", get, post, tls));
        Assert.Equal(new[] { tls }, Filter("https", get, post, tls));
        Assert.Equal(new[] { get, post }, Filter("clear", get, post, tls));
        Assert.Equal(new[] { get }, Filter("http1", get, post, tls));
        Assert.Equal(new[] { post }, Filter("http2", get, post, tls));
        Assert.Empty(Filter("method == DELETE", get, post, tls));
    }

    [Fact]
    public void Apply_MatchesAppDimensionFields_AndLeavesAppIdToDisplayFilter()
    {
        var row = Row(1, "GET", "example.com", "pass", 7312, 1200, ProtocolId.Http1, "http", "clear");

        Assert.Contains(row, Filter("app.name == \"app.exe\"", row));
        Assert.Contains(row, Filter("app == app.exe", row));
        Assert.Contains(row, Filter("app.name contains \"app\"", row));
        Assert.Contains(row, Filter("app.pid == 7312", row));
        Assert.Empty(Filter("app.name == \"chrome.exe\"", row));
        Assert.Empty(Filter("app.pid == 1", row));

        // app.path 走事务语法（取包上的进程路径）；app.id 不属事务语法，交回显示过滤器（包级 app.* 字段）处理
        var withPath = row with { Packet = row.Packet with { ProcessPath = @"C:////Apps////chrome.exe" } };
        Assert.Contains(withPath, Filter("app.path contains \"Chrome\"", row, withPath));
        Assert.Empty(Filter("app.path contains \"Chrome\"", row));
        Assert.False(TxnFilter.TryCompile("app.id == \"win:path:abc\"", out _));
    }

    private static IReadOnlyList<TxnRow> Filter(string expression, params TxnRow[] rows)
    {
        Assert.True(TxnFilter.TryCompile(expression, out var filter));
        return filter.Apply(rows);
    }

    private static TxnRow Row(
        long id,
        string method,
        string host,
        string statusKey,
        int pid,
        int length,
        ProtocolId app,
        string protoKey,
        string cryptoKey)
    {
        var packet = new PacketRowDto(
            id,
            id,
            DateTimeOffset.UnixEpoch,
            ProtocolId.Ethernet,
            app,
            "tcp 10.0.0.1:1234 -> 10.0.0.2:80",
            length,
            length,
            PacketDirection.Outbound,
            PacketVerdict.Pass,
            ExpertCount: 0,
            ProcessName: "app.exe",
            Pid: pid,
            OwnerKey: "inferred",
            HttpMethod: method == "—" ? null : method,
            HttpHost: host,
            HttpPath: "/",
            HttpStatus: 200);
        var label = app switch
        {
            ProtocolId.Http1 => "HTTP/1.1",
            ProtocolId.Http2 => "HTTP/2",
            ProtocolId.Tls => "TLS",
            _ => "TCP",
        };
        return new TxnRow(
            packet,
            "00:00:00.000",
            "app.exe",
            method,
            label,
            protoKey,
            host,
            "/",
            statusKey == "blocked" ? "已拦截" : "放行",
            statusKey,
            "推断",
            "inferred",
            cryptoKey == "tunnel" ? "未解密" : "明文",
            cryptoKey,
            200);
    }
}
