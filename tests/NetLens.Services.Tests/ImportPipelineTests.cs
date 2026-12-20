namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using Xunit;

public sealed class ImportPipelineTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public ImportPipelineTests() => Directory.CreateDirectory(_workspace);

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
    public async Task LNK01_ImportPcap_CreatesClosedSessionWithOrderedPackets()
    {
        var file = WritePcap();
        using var host = new TestHost();

        var handle = await host.Sessions.ImportAsync(file, "demo", CancellationToken.None);
        var session = await host.Sessions.GetAsync(handle.SessionId, CancellationToken.None);

        Assert.Equal("demo", handle.Name);
        Assert.NotNull(session);
        Assert.Equal(SessionState.Closed, session!.State);
        Assert.Equal(2, session.PacketCount);
        Assert.True(session.ByteCount > 0);

        var records = new List<PacketRecord>();
        await foreach (var record in host.Query.QueryPacketsAsync(new PacketQuery(handle.SessionId), CancellationToken.None))
        {
            records.Add(record);
        }

        Assert.Equal(2, records.Count);
        Assert.Equal(new long[] { 1, 2 }, records.Select(r => r.Sequence).ToArray());
        Assert.Equal(ProtocolId.Http1, records[0].AppProtocol);
        Assert.Equal(ProtocolId.Dns, records[1].AppProtocol);
        Assert.All(records, r => Assert.NotNull(r.FlowKey));
    }

    [Fact]
    public async Task Import_TlsAndQuicFrames_ResolveApplicationProtocols()
    {
        byte[] tlsRecord = [0x17, 0x03, 0x03, 0x00, 0x06, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06];
        byte[] quicPayload =
        [
            0xC3, 0x00, 0x00, 0x00, 0x01, 0x08, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x04, 0xAA, 0xBB, 0xCC, 0xDD, 0x00, 0x14, 0x00, 0x01,
        ];
        var start = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var path = Path.Combine(_workspace, "application.pcap");
        File.WriteAllBytes(path, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 2], 54321, 443, 1000, 0, 0x18, tlsRecord)),
            (start.AddMilliseconds(5), PcapFixture.UdpFrame([10, 0, 0, 1], [10, 0, 0, 2], 54321, 443, quicPayload)),
        ]));

        using var host = new TestHost();
        var handle = await host.Sessions.ImportAsync(path, "app", CancellationToken.None);
        var records = new List<PacketRecord>();
        await foreach (var record in host.Query.QueryPacketsAsync(new PacketQuery(handle.SessionId), CancellationToken.None))
        {
            records.Add(record);
        }

        Assert.Equal(2, records.Count);
        Assert.Equal(ProtocolId.Tls, records[0].AppProtocol);
        Assert.Equal(ProtocolId.Quic, records[1].AppProtocol);
        Assert.Equal(ProtocolId.Udp, records[1].FlowKey!.Value.Transport);
    }

    [Fact]
    public async Task Inspect_ReplaysDissectionTree_ForStoredPacket()
    {
        var file = WritePcap();
        using var host = new TestHost();
        var handle = await host.Sessions.ImportAsync(file, null, CancellationToken.None);

        var inspection = await host.Inspection.InspectAsync(1, CancellationToken.None);

        Assert.NotNull(inspection);
        Assert.NotNull(inspection!.Dissection);
        Assert.Equal(DissectionOutcome.Complete, inspection.Dissection!.Outcome);
        Assert.NotNull(inspection.Dissection.Root.Find("eth"));
        Assert.NotNull(inspection.Dissection.Root.Find("ip"));
        Assert.NotNull(inspection.Dissection.Root.Find("tcp"));
        Assert.NotNull(inspection.Dissection.Root.Find("http"));
        Assert.Equal(handle.SessionId, inspection.Record.SessionId);
    }

    [Fact]
    public async Task ExportPcapng_ThenReimport_PreservesPacketsAcrossSessions()
    {
        var file = WritePcap();
        var exportPath = Path.Combine(_workspace, "out.pcapng");
        using var host = new TestHost();

        var first = await host.Sessions.ImportAsync(file, "first", CancellationToken.None);
        await host.Sessions.ExportPcapngAsync(first.SessionId, exportPath, CancellationToken.None);
        var second = await host.Sessions.ImportAsync(exportPath, "second", CancellationToken.None);

        Assert.True(File.Exists(exportPath));
        Assert.Equal(2, await host.Query.CountPacketsAsync(second.SessionId, CancellationToken.None));

        var original = await host.Query.GetPacketAsync(1, CancellationToken.None);
        var reimported = await host.Query.GetPacketAsync(3, CancellationToken.None);
        Assert.NotNull(original);
        Assert.NotNull(reimported);
        Assert.Equal(original!.Buffer!.Memory.ToArray(), reimported!.Buffer!.Memory.ToArray());
    }

    [Fact]
    public async Task Import_UnsupportedContent_ThrowsStructuredError_AndReleasesBuffers()
    {
        var badFile = Path.Combine(_workspace, "bad.bin");
        await File.WriteAllTextAsync(badFile, "definitely not a capture file", Encoding.ASCII, CancellationToken.None);
        using var host = new TestHost();

        var ex = await Assert.ThrowsAsync<NetLensException>(() => host.Sessions.ImportAsync(badFile, null, CancellationToken.None));

        Assert.Equal("capture.file.unsupported", ex.Code);
        Assert.Equal(0, host.Pool.Outstanding);
    }

    [Fact]
    public async Task DisposeStore_ReleasesAllRentedBuffers()
    {
        var file = WritePcap();
        var host = new TestHost();
        await host.Sessions.ImportAsync(file, null, CancellationToken.None);
        Assert.True(host.Pool.Outstanding > 0);

        host.Dispose();

        Assert.Equal(0, host.Pool.Outstanding);
    }

    private string WritePcap()
    {
        var path = Path.Combine(_workspace, "sample.pcap");
        var start = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var bytes = PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(15), PcapFixture.DnsQueryFrame()),
        ]);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
