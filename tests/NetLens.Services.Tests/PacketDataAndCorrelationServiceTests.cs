namespace NetLens.Services.Tests;

using System.Net;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Correlation;
using NetLens.Services.Data;
using Xunit;

/// <summary><see cref="PacketDataService"/> 服务行为：格式清单、探测、读取与保存编排。</summary>
public sealed class PacketDataServiceTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public PacketDataServiceTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public void ListFormats_ReportsReadWriteCapabilities()
    {
        using var host = new TestHost();
        var service = new PacketDataService(host.Store);

        var formats = service.ListFormats();

        Assert.Equal(5, formats.Count);
        Assert.All(formats, static format => Assert.Equal("builtin", format.Owner));
        Assert.True(formats.Single(item => item.FormatId == "pcapng").CanRead);
        Assert.True(formats.Single(item => item.FormatId == "pcapng").CanWrite);
        Assert.True(formats.Single(item => item.FormatId == "pcap").CanRead);
        Assert.False(formats.Single(item => item.FormatId == "pcap").CanWrite);
        Assert.True(formats.Single(item => item.FormatId == "har").CanWrite);
        Assert.False(formats.Single(item => item.FormatId == "json").CanRead);
    }

    [Fact]
    public async Task DetectFormat_RecognizesPcapAndHar_AndRestoresPosition()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var service = new PacketDataService(host.Store);
        var pcap = PcapFixture.BuildPcap([(DateTimeOffset.UnixEpoch, PcapFixture.HttpGetFrame())]);

        using (var stream = new MemoryStream(pcap))
        {
            Assert.Equal("pcap", await service.DetectFormatAsync(stream, ct));
            Assert.Equal(0, stream.Position);
        }

        var har = System.Text.Encoding.UTF8.GetBytes("""{"log":{"version":"1.2","entries":[]}}""");
        using (var stream = new MemoryStream(har))
        {
            Assert.Equal("har", await service.DetectFormatAsync(stream, ct));
        }

        using (var unknown = new MemoryStream([1, 2, 3, 4, 5, 6]))
        {
            Assert.Null(await service.DetectFormatAsync(unknown, ct));
        }
    }

    [Fact]
    public async Task ReadPcap_HonorsMaxPacketsAndMaxPacketBytes()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var service = new PacketDataService(host.Store);
        var pcap = PcapFixture.BuildPcap(
        [
            (DateTimeOffset.UnixEpoch, PcapFixture.HttpGetFrame()),
            (DateTimeOffset.UnixEpoch.AddSeconds(1), PcapFixture.DnsQueryFrame()),
        ]);

        var all = await CollectAsync(service, "pcap", pcap, null, ct);
        Assert.Equal(2, all.Count);
        Assert.All(all, static packet => Assert.True(packet.Data.Length > 0));

        var limited = await CollectAsync(service, "pcap", pcap, new PacketFormatReadOptions(MaxPackets: 1), ct);
        Assert.Single(limited);

        var truncated = await CollectAsync(service, "pcap", pcap, new PacketFormatReadOptions(MaxPacketBytes: 20, MaxPackets: 1), ct);
        Assert.Equal(20, Assert.Single(truncated).Data.Length);

        var invalid = await Assert.ThrowsAsync<NetLensException>(() => CollectAsync(service, "json", pcap, null, ct));
        Assert.Equal("packet.data.format_unsupported", invalid.Error.Code);
    }

    [Fact]
    public async Task SavePcapngAndJson_WritesOutput_AndRoundTripsThroughDetect()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var sessionId = await ImportPcapAsync(host, ct);
        var service = new PacketDataService(host.Store);

        using var pcapng = new MemoryStream();
        var savedPcap = await service.SaveAsync(new PacketSaveRequest("pcapng", sessionId), pcapng, null, ct);
        Assert.True(savedPcap.IsSuccess);
        Assert.Equal("pcapng", savedPcap.Value!.FormatId);
        Assert.Equal(2, savedPcap.Value.PacketCount);
        Assert.Equal(pcapng.Length, savedPcap.Value.BytesWritten);
        pcapng.Position = 0;
        Assert.Equal("pcapng", await service.DetectFormatAsync(pcapng, ct));

        using var json = new MemoryStream();
        var savedJson = await service.SaveAsync(new PacketSaveRequest("JSON", sessionId), json, null, ct);
        Assert.True(savedJson.IsSuccess);
        Assert.Equal(2, savedJson.Value!.PacketCount);
        Assert.True(savedJson.Value.BytesWritten > 0);
        Assert.Contains("\"packets\"", System.Text.Encoding.UTF8.GetString(json.ToArray()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_ValidatesRequestAndUnsupportedOptions()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var sessionId = await ImportPcapAsync(host, ct);
        var service = new PacketDataService(host.Store);
        using var output = new MemoryStream();

        var invalidSession = await service.SaveAsync(new PacketSaveRequest("pcapng", 0), output, null, ct);
        Assert.False(invalidSession.IsSuccess);
        Assert.Equal("packet.data.invalid_session", invalidSession.Error!.Code);

        var missing = await service.SaveAsync(new PacketSaveRequest("pcapng", 999999), output, null, ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("packet.data.session_not_found", missing.Error.Code);

        var readOnly = await service.SaveAsync(new PacketSaveRequest("pcap", sessionId), output, null, ct);
        Assert.False(readOnly.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, readOnly.Error!.Kind);
        Assert.Equal("packet.data.format_unsupported", readOnly.Error.Code);

        var notes = await service.SaveAsync(new PacketSaveRequest("pcapng", sessionId, IncludeNotes: true), output, null, ct);
        Assert.False(notes.IsSuccess);
        Assert.Equal("packet.data.notes_unsupported", notes.Error!.Code);

        var decrypt = await service.SaveAsync(new PacketSaveRequest("pcapng", sessionId, DecryptApplicationLayer: true), output, null, ct);
        Assert.False(decrypt.IsSuccess);
        Assert.Equal("packet.data.decrypt_unsupported", decrypt.Error!.Code);

        var har = await service.SaveAsync(new PacketSaveRequest("har", sessionId), output, null, ct);
        Assert.False(har.IsSuccess);
        Assert.Equal("packet.data.har_unavailable", har.Error!.Code);

        var exchangeSubset = await service.SaveAsync(new PacketSaveRequest("pcapng", sessionId, ExchangeIds: [1]), output, null, ct);
        Assert.False(exchangeSubset.IsSuccess);
        Assert.Equal("packet.data.exchange_subset_unsupported", exchangeSubset.Error!.Code);
    }

    private static async Task<List<RawPacket>> CollectAsync(
        PacketDataService service,
        string formatId,
        byte[] bytes,
        PacketFormatReadOptions? options,
        CancellationToken ct)
    {
        using var stream = new MemoryStream(bytes);
        var packets = new List<RawPacket>();
        await foreach (var packet in service.ReadAsync(formatId, stream, options, ct))
        {
            packets.Add(packet);
        }

        return packets;
    }

    private async Task<long> ImportPcapAsync(TestHost host, CancellationToken ct)
    {
        var start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
        var path = Path.Combine(_workspace, "data.pcap");
        File.WriteAllBytes(path, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(5), PcapFixture.DnsQueryFrame()),
        ]));
        var handle = await host.Sessions.ImportAsync(path, "data", ct);
        return handle.SessionId;
    }
}

/// <summary><see cref="TrafficCorrelationService"/> 服务行为：会话登记、端点对+时间窗匹配与去重决策。</summary>
public sealed class TrafficCorrelationServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Resolve_MatchesEndpointPairTransportAndWindow()
    {
        var service = new TrafficCorrelationService();
        service.RegisterExchange(MakeExchange(1, ExchangeOrigin.Proxy, "10.0.0.1", 1234, "10.0.0.2", 80, Start));

        var forward = MakePacket(1, Start.AddSeconds(2), "10.0.0.1", 1234, "10.0.0.2", 80);
        Assert.True(service.TryResolveExchange(forward, out var matched));
        Assert.Equal(1, matched!.Id);

        var reverse = MakePacket(2, Start.AddSeconds(3), "10.0.0.2", 80, "10.0.0.1", 1234);
        Assert.True(service.TryResolveExchange(reverse, out var reverseMatched));
        Assert.Equal(1, reverseMatched!.Id);

        var outsideWindow = MakePacket(3, Start.AddSeconds(31), "10.0.0.1", 1234, "10.0.0.2", 80);
        Assert.False(service.TryResolveExchange(outsideWindow, out _));

        var udp = MakePacket(4, Start.AddSeconds(1), "10.0.0.1", 1234, "10.0.0.2", 80, ProtocolId.Udp);
        Assert.False(service.TryResolveExchange(udp, out _));

        var otherPort = MakePacket(5, Start.AddSeconds(1), "10.0.0.1", 5555, "10.0.0.2", 80);
        Assert.False(service.TryResolveExchange(otherPort, out _));
    }

    [Fact]
    public void Decide_CountsMatchesAndDuplicates_ByExchangeOrigin()
    {
        var service = new TrafficCorrelationService();
        service.RegisterExchange(MakeExchange(1, ExchangeOrigin.Proxy, "10.0.0.1", 1234, "10.0.0.2", 80, Start));
        service.RegisterExchange(MakeExchange(2, ExchangeOrigin.RawReassembled, "10.0.0.1", 2345, "10.0.0.2", 443, Start));
        var proxyPacket = MakePacket(1, Start, "10.0.0.1", 1234, "10.0.0.2", 80);
        var rawPacket = MakePacket(2, Start, "10.0.0.1", 2345, "10.0.0.2", 443);

        Assert.Equal(DedupDecision.KeepRaw, service.Decide(proxyPacket, null));
        Assert.Equal(DedupDecision.KeepProxy, service.Decide(proxyPacket, service.TryResolveExchange(proxyPacket, out var proxy) ? proxy : null));
        Assert.Equal(DedupDecision.KeepBoth, service.Decide(rawPacket, service.TryResolveExchange(rawPacket, out var raw) ? raw : null));

        var stats = service.Stats;
        Assert.Equal(2, stats.Matched);
        Assert.Equal(1, stats.Duplicates);
        Assert.Equal(2, stats.Exchanges);
    }

    [Fact]
    public void Capacities_EvictOldestExchangesAndRawSnapshots()
    {
        var service = new TrafficCorrelationService(TimeSpan.FromSeconds(5), exchangeCapacity: 2, rawHistoryCapacity: 2);
        service.RegisterExchange(MakeExchange(1, ExchangeOrigin.Proxy, "10.0.0.1", 1001, "10.0.0.2", 80, Start));
        service.RegisterExchange(MakeExchange(2, ExchangeOrigin.Proxy, "10.0.0.1", 1002, "10.0.0.2", 80, Start));
        service.RegisterExchange(MakeExchange(3, ExchangeOrigin.Proxy, "10.0.0.1", 1003, "10.0.0.2", 80, Start));

        Assert.False(service.TryResolveExchange(MakePacket(1, Start, "10.0.0.1", 1001, "10.0.0.2", 80), out _));
        Assert.True(service.TryResolveExchange(MakePacket(2, Start, "10.0.0.1", 1002, "10.0.0.2", 80), out _));
        Assert.True(service.TryResolveExchange(MakePacket(3, Start, "10.0.0.1", 1003, "10.0.0.2", 80), out _));
        Assert.Equal(2, service.Stats.Exchanges);

        service.RegisterRawPacket(MakePacket(11, Start, "10.0.0.1", 1001, "10.0.0.2", 80));
        service.RegisterRawPacket(MakePacket(12, Start, "10.0.0.1", 1002, "10.0.0.2", 80));
        service.RegisterRawPacket(MakePacket(13, Start, "10.0.0.1", 1003, "10.0.0.2", 80));
        Assert.Equal(3, service.Stats.RawPackets);
        Assert.Equal(2, service.Stats.RawHistory);
    }

    [Fact]
    public void SameExchangeId_ReplacesPreviousRegistration_AndInterpolationPicksNearest()
    {
        var service = new TrafficCorrelationService();
        service.RegisterExchange(MakeExchange(1, ExchangeOrigin.Proxy, "10.0.0.1", 1234, "10.0.0.2", 80, Start));
        service.RegisterExchange(MakeExchange(1, ExchangeOrigin.Proxy, "10.0.0.1", 1234, "10.0.0.3", 80, Start));

        Assert.False(service.TryResolveExchange(MakePacket(1, Start, "10.0.0.1", 1234, "10.0.0.2", 80), out _));
        Assert.True(service.TryResolveExchange(MakePacket(2, Start, "10.0.0.1", 1234, "10.0.0.3", 80), out _));
        Assert.Equal(1, service.Stats.Exchanges);

        service.RegisterExchange(MakeExchange(2, ExchangeOrigin.Proxy, "10.0.0.1", 9999, "10.0.0.9", 80, Start));
        service.RegisterExchange(MakeExchange(3, ExchangeOrigin.Proxy, "10.0.0.1", 9999, "10.0.0.9", 80, Start.AddSeconds(10)));
        Assert.True(service.TryResolveExchange(MakePacket(3, Start.AddSeconds(11), "10.0.0.1", 9999, "10.0.0.9", 80), out var nearest));
        Assert.Equal(3, nearest!.Id);
        Assert.True(service.TryResolveExchange(MakePacket(4, Start.AddSeconds(1), "10.0.0.1", 9999, "10.0.0.9", 80), out var earlier));
        Assert.Equal(2, earlier!.Id);
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TrafficCorrelationService(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TrafficCorrelationService(exchangeCapacity: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TrafficCorrelationService(rawHistoryCapacity: 0));

        var service = new TrafficCorrelationService();
        Assert.False(service.TryResolveExchange(new PacketRecord { Id = 1, Timestamp = Start }, out _));
    }

    private static Exchange MakeExchange(long id, ExchangeOrigin origin, string clientIp, int clientPort, string serverIp, int serverPort, DateTimeOffset startedAt) =>
        new()
        {
            Id = id,
            Origin = origin,
            Connection = new ConnectionInfo(
                new Endpoint(IPAddress.Parse(clientIp), clientPort),
                new Endpoint(IPAddress.Parse(serverIp), serverPort)),
            Request = new HttpRequestData("GET", "http", "example.com", "/", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, startedAt),
            Timing = new ExchangeTiming(startedAt),
        };

    private static PacketRecord MakePacket(long id, DateTimeOffset at, string srcIp, int srcPort, string dstIp, int dstPort, ProtocolId transport = ProtocolId.Tcp) =>
        new()
        {
            Id = id,
            Timestamp = at,
            FlowKey = new FlowKey(transport, IPAddress.Parse(srcIp), srcPort, IPAddress.Parse(dstIp), dstPort),
        };
}
