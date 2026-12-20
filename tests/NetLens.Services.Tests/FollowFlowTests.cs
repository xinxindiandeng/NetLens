namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Follow;
using Xunit;

public sealed class FollowFlowTests : IDisposable
{
    private static readonly byte[] ClientIp = [10, 0, 0, 1];
    private static readonly byte[] ServerIp = [10, 0, 0, 2];
    private static readonly DateTimeOffset Start = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public FollowFlowTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 忽略清理失败。
        }
    }

    [Fact]
    public async Task Follow_TcpWithOutOfOrderAndRetransmission_ReassemblesBothDirections()
    {
        var pcapPath = WriteHttpPcap("http.pcap");
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, pcapPath, "follow");

        var flows = await host.ListFlowsUseCase().ExecuteAsync(sessionId, CancellationToken.None);
        Assert.True(flows.IsSuccess);
        var flow = Assert.Single(flows.Value!);
        Assert.Equal(5, flow.Packets);
        Assert.Equal(ProtocolId.Http1, flow.Application);

        var followed = await host.FollowUseCase().ExecuteAsync(sessionId, flow.FlowId, new FollowOptions(), CancellationToken.None);
        Assert.True(followed.IsSuccess);
        var dto = followed.Value!;
        Assert.Equal(RequestText.Length, dto.ForwardBytes);
        Assert.Equal(ResponseText.Length, dto.ReverseBytes);
        Assert.Equal(5, dto.PacketCount);
        Assert.Equal(0, dto.GapCount);
        Assert.Equal(1, CountOccurrences(dto.Text, "GET /hello HTTP/1.1"));
        Assert.Contains("HTTP/1.1 200 OK", dto.Text);
    }

    [Fact]
    public async Task Follow_SupportsDirectionFilterAndHexDump()
    {
        var pcapPath = WriteHttpPcap("http.pcap");
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, pcapPath, "follow");
        var flowId = (await host.ListFlowsUseCase().ExecuteAsync(sessionId, CancellationToken.None)).Value![0].FlowId;

        var reverse = await host.FollowUseCase().ExecuteAsync(sessionId, flowId, new FollowOptions(Only: FlowDirection.Reverse), CancellationToken.None);
        Assert.True(reverse.IsSuccess);
        Assert.Contains("HTTP/1.1 200 OK", reverse.Value!.Text);
        Assert.DoesNotContain("GET /hello", reverse.Value.Text);

        var hex = await host.FollowUseCase().ExecuteAsync(sessionId, flowId, new FollowOptions(IncludeHex: true), CancellationToken.None);
        Assert.True(hex.IsSuccess);
        Assert.Contains("47 45 54", hex.Value!.Text);
    }

    [Fact]
    public async Task Follow_PersistsAcrossSqliteReopen()
    {
        var dbPath = Path.Combine(_workspace, "netlens.db");
        var pcapPath = WriteHttpPcap("http.pcap");
        long sessionId;
        using (var first = new TestHost(databasePath: dbPath))
        {
            sessionId = await ImportAsync(first, pcapPath, "sqlite-follow");
        }

        using var second = new TestHost(databasePath: dbPath);
        var flows = await second.ListFlowsUseCase().ExecuteAsync(sessionId, CancellationToken.None);
        Assert.True(flows.IsSuccess);
        var flow = Assert.Single(flows.Value!);
        Assert.Equal(5, flow.Packets);

        var followed = await second.FollowUseCase().ExecuteAsync(sessionId, flow.FlowId, new FollowOptions(), CancellationToken.None);
        Assert.True(followed.IsSuccess);
        Assert.Equal(1, CountOccurrences(followed.Value!.Text, "GET /hello HTTP/1.1"));
        Assert.Equal(RequestText.Length, followed.Value.ForwardBytes);
    }

    [Fact]
    public async Task Follow_UdpFlow_ListsDatagramsInBothDirections()
    {
        var pcapPath = Path.Combine(_workspace, "dns.pcap");
        File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap(
        [
            (Start, PcapFixture.DnsQueryFrame()),
            (Start.AddMilliseconds(15), PcapFixture.DnsQueryFrame()),
        ]));
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, pcapPath, "dns");
        var flowId = (await host.ListFlowsUseCase().ExecuteAsync(sessionId, CancellationToken.None)).Value![0].FlowId;

        var followed = await host.FollowUseCase().ExecuteAsync(sessionId, flowId, new FollowOptions(), CancellationToken.None);
        Assert.True(followed.IsSuccess);
        Assert.Equal(2, followed.Value!.DatagramCount);
        Assert.Contains("2 个数据报", followed.Value.Text);
        Assert.Contains("Dns", followed.Value.Text);
    }

    [Fact]
    public async Task Follow_MissingOrInvalidTarget_ReturnsStructuredErrors()
    {
        var pcapPath = WriteHttpPcap("http.pcap");
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, pcapPath, "errors");

        var missing = await host.FollowUseCase().ExecuteAsync(sessionId, 999, null, CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("follow.flow.not_found", missing.Error.Code);

        var invalid = await host.FollowUseCase().ExecuteAsync(sessionId, 0, null, CancellationToken.None);
        Assert.False(invalid.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalid.Error!.Kind);
        Assert.Equal("follow.invalid_flow", invalid.Error.Code);
    }

    private const string RequestText = "GET /hello HTTP/1.1\r\nHost: example.com\r\n\r\n";
    private const string ResponseText = "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nOK";

    private string WriteHttpPcap(string fileName)
    {
        var request = Encoding.ASCII.GetBytes(RequestText);
        var response = Encoding.ASCII.GetBytes(ResponseText);
        var part1 = request[..10];
        var part2 = request[10..25];
        var part3 = request[25..];
        var frames = new (DateTimeOffset Timestamp, byte[] Frame)[]
        {
            (Start, PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000, 0, 0x18, part1)),
            (Start.AddMilliseconds(10), PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000 + 25, 0, 0x18, part3)),
            (Start.AddMilliseconds(20), PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000 + 10, 0, 0x18, part2)),
            (Start.AddMilliseconds(30), PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000, 0, 0x18, part1)),
            (Start.AddMilliseconds(40), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000, 1025, 0x18, response)),
        };
        var path = Path.Combine(_workspace, fileName);
        File.WriteAllBytes(path, PcapFixture.BuildPcap(frames));
        return path;
    }

    private static async Task<long> ImportAsync(TestHost host, string pcapPath, string name)
    {
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, name, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        return imported.Value!.SessionId;
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
