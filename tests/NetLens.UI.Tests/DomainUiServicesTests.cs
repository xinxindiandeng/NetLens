namespace NetLens.UI.Tests;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Models;
using NetLens.Services.Codec;
using NetLens.Services.Toolbox;
using NetLens.UI;
using NetLens.UI.Services;
using Xunit;

/// <summary>
/// P1 收口 UI 领域服务测试（UI 规范 §26.5）：流量统计环形历史、封包比对分页、
/// 包展示投影缓存、工具箱与解码器目录服务门面。
/// </summary>
public sealed class DomainUiServicesTests
{
    [Fact]
    public void TrafficStatsService_RecordsRingHistory_EvictsOldest()
    {
        var service = new TrafficStatsService(historyCapacity: 2);
        var first = new[] { Packet(1, ProtocolId.Http1, "tcp a -> b", 100) };
        var second = new[] { Packet(2, ProtocolId.Dns, "udp a -> c", 60) };

        var s1 = service.Record(first);
        var s2 = service.Record(second);
        Assert.Equal(1, s1.Packets);
        Assert.Equal(1, s2.Packets);
        Assert.Equal(2, service.History.Count);

        // 第三次记录淘汰最旧一条（保留第二次与空结果）
        service.Record(null);
        Assert.Equal(2, service.History.Count);
        Assert.Equal(60, service.History[0].Bytes);
        Assert.Equal(0, service.History[^1].Packets);

        Assert.Throws<ArgumentOutOfRangeException>(() => new TrafficStatsService(0));
        service.Clear();
        Assert.Empty(service.History);
    }

    [Fact]
    public void PacketCompareService_ComparesAndPagesBlocks()
    {
        var result = PacketCompareService.Compare("a\nb\nc\nd\ne", "a\nX\nc\nY\ne");
        Assert.False(result.Identical);
        Assert.Equal(5, result.Blocks.Count);

        var page0 = PacketCompareService.Page(result, 0, pageSize: 2);
        Assert.Equal(0, page0.PageIndex);
        Assert.Equal(3, page0.PageCount);
        Assert.Equal(2, page0.Blocks.Count);
        Assert.Equal(5, page0.TotalBlocks);

        var last = PacketCompareService.Page(result, 99, pageSize: 2);
        Assert.Equal(2, last.PageIndex);
        Assert.Single(last.Blocks);

        Assert.Throws<ArgumentOutOfRangeException>(() => PacketCompareService.Page(result, 0, 0));
        var empty = PacketCompareService.Page(LineDiff.Compare(string.Empty, string.Empty), 0);
        Assert.Equal(1, empty.PageCount);
        Assert.Empty(empty.Blocks);
        Assert.Equal(0, empty.TotalBlocks);
    }

    [Fact]
    public void PacketPresentationService_FormatsAndCachesSameDetailInstance()
    {
        var service = new PacketPresentationService(cacheCapacity: 2);
        var detail = Detail(1);

        var first = service.FormatDetail(detail);
        Assert.Contains("包 #1", first, StringComparison.Ordinal);
        Assert.Contains("（无协议树）", first, StringComparison.Ordinal);
        Assert.Equal(1, service.CachedCount);
        Assert.Equal(first, service.FormatDetail(detail));
        Assert.Equal(1, service.CachedCount);

        // 容量 2：第三次投影淘汰最旧包
        service.FormatDetail(Detail(2));
        service.FormatDetail(Detail(3));
        Assert.Equal(2, service.CachedCount);

        Assert.Throws<ArgumentOutOfRangeException>(() => new PacketPresentationService(0));
        service.Clear();
        Assert.Equal(0, service.CachedCount);
    }

    [Fact]
    public async Task ToolboxAndDecoderServices_DelegateToUseCases()
    {
        var ct = TestContext.Current.CancellationToken;
        var runner = new UseCaseRunner();
        var toolbox = new ToolboxService(new ListProtocolToolsUseCase(runner), new RunProtocolToolUseCase(runner));

        var tools = await toolbox.ListAsync(ct);
        Assert.True(tools.IsSuccess);
        Assert.Equal(ProtocolToolCatalog.All.Count, tools.Value!.Count);
        Assert.All(tools.Value, tool => Assert.True(tool.Implemented));

        var run = await toolbox.RunAsync("doh", "example.com", ct);
        Assert.True(run.IsSuccess);
        Assert.Contains("dns-query?dns=", run.Value!.Output, StringComparison.Ordinal);

        var decoders = new DecoderCatalogService(new ListDecodersUseCase(runner), new RunDecoderUseCase(runner));
        var list = await decoders.ListAsync(ct);
        Assert.True(list.IsSuccess);
        Assert.Equal(7, list.Value!.Count);

        var encoded = await decoders.RunAsync("base64", "Hello", encode: true, ct);
        Assert.True(encoded.IsSuccess);
        Assert.Equal("SGVsbG8=", encoded.Value!.Output);

        var decoded = await decoders.RunAsync("base64", encoded.Value.Output, encode: false, ct);
        Assert.True(decoded.IsSuccess);
        Assert.Equal("Hello", decoded.Value!.Output);
    }

    private static PacketRowDto Packet(long id, ProtocolId app, string? flow, int bytes) =>
        new(
            id,
            id,
            DateTimeOffset.UnixEpoch.AddSeconds(id),
            ProtocolId.Ethernet,
            app,
            flow,
            bytes,
            bytes,
            PacketDirection.Outbound,
            PacketVerdict.Pass,
            0);

    private static PacketDetailDto Detail(long id) =>
        new(
            id,
            id,
            1,
            DateTimeOffset.UnixEpoch.AddSeconds(id),
            ProtocolId.Ethernet,
            ProtocolId.Http1,
            60,
            60,
            PacketDirection.Outbound,
            PacketVerdict.Pass,
            DissectionOutcome.Complete,
            null,
            []);
}
