namespace NetLens.Services.Tests;

using System.Net;
using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using NetLens.Services.Capture;
using Xunit;

/// <summary>网卡通道进程归属装饰器测试（不丢包、只补归属；未命中保持原样，不伪造）。</summary>
public sealed class NicAttributionSourceTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReadAsync_AttachesOwnership_ForMatchingOutboundAndInboundPackets()
    {
        var owners = new FakeOwners();
        owners.Entries.Add(new ConnectionOwnerEntry(
            ProtocolId.Tcp,
            IPAddress.Parse("10.0.0.1"),
            12345,
            IPAddress.Parse("10.0.0.2"),
            80,
            4242));
        var catalog = new FakeCatalog();
        catalog.Processes.Add(new RunningProcessInfo(4242, "curl.exe", @"C:\Tools\curl.exe"));

        var frames = new[]
        {
            new RawPacket(PcapFixture.HttpGetFrame(), LinkType: 1, Timestamp: BaseTime),
            new RawPacket(PcapFixture.TcpFrame([10, 0, 0, 2], [10, 0, 0, 1], 80, 12345, 1, 1, 0x10, []), LinkType: 1, Timestamp: BaseTime.AddMilliseconds(5)),
            new RawPacket(PcapFixture.DnsQueryFrame(), LinkType: 1, Timestamp: BaseTime.AddMilliseconds(10)),
        };
        var source = new NicAttributionSource(new FiniteSource(frames), owners, catalog, TimeSpan.Zero, TimeSpan.Zero);

        Assert.True(source.Capabilities.SupportsProcessAttribution);
        Assert.Equal(CaptureSourceKind.Pcap, source.Kind);

        var output = await ReadAllAsync(source);

        Assert.Equal(3, output.Count);
        var outbound = output[0].Ownership;
        Assert.NotNull(outbound);
        Assert.Equal("curl.exe", outbound!.ProcessName);
        Assert.Equal(4242, outbound.Pid);
        Assert.Equal(@"C:\Tools\curl.exe", outbound.Path);
        Assert.Equal(AppAttributionSource.WindowsTcpTable, outbound.Source);
        Assert.Equal(AttributionConfidence.High, outbound.Confidence);
        Assert.Equal(4242, output[0].OwnerPidHint);

        // 入站包（目的端为本地进程）同样按连接表归属。
        var inbound = output[1].Ownership;
        Assert.NotNull(inbound);
        Assert.Equal("curl.exe", inbound!.ProcessName);
        Assert.Equal(4242, inbound.Pid);

        // DNS 帧未命中连接表：保持原样（不伪造归属，也不丢包）。
        Assert.Null(output[2].Ownership);
    }

    [Fact]
    public async Task ReadAsync_KeepsPackets_WhenNoOwnerMatched_OrProcessUnknown()
    {
        var owners = new FakeOwners();
        var catalog = new FakeCatalog();
        var frames = new[]
        {
            new RawPacket(PcapFixture.HttpGetFrame(), LinkType: 1, Timestamp: BaseTime),
            new RawPacket(PcapFixture.DnsQueryFrame(), LinkType: 1, Timestamp: BaseTime.AddMilliseconds(5)),
        };
        var source = new NicAttributionSource(new FiniteSource(frames), owners, catalog, TimeSpan.Zero, TimeSpan.Zero);

        var output = await ReadAllAsync(source);

        Assert.Equal(2, output.Count);
        Assert.All(output, packet => Assert.Null(packet.Ownership));
        Assert.Equal(frames[0].Data.Length, output[0].Data.Length);

        // 连接表命中 PID 但进程信息取不到：仍不附带归属。
        owners.Entries.Add(new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80, 9999));
        var second = await ReadAllAsync(new NicAttributionSource(new FiniteSource([frames[0]]), owners, catalog, TimeSpan.Zero, TimeSpan.Zero));
        Assert.Null(Assert.Single(second).Ownership);
    }

    [Fact]
    public async Task ReadAsync_KeepsExistingOwnership_WithoutQueryingTable()
    {
        var owners = new FakeOwners();
        var catalog = new FakeCatalog();
        var preset = new PacketOwnership("win:name:app", "app.exe", 100, null, AppAttributionSource.Unknown, AttributionConfidence.Exact);
        var frames = new[] { new RawPacket(PcapFixture.HttpGetFrame(), LinkType: 1, Timestamp: BaseTime, Ownership: preset) };
        var source = new NicAttributionSource(new FiniteSource(frames), owners, catalog, TimeSpan.Zero, TimeSpan.Zero);

        var output = await ReadAllAsync(source);

        Assert.Same(preset, Assert.Single(output).Ownership);
        Assert.Equal(0, owners.SnapshotCalls);
    }

    [Fact]
    public async Task NicCapture_StoresPacketOwnership_AndQueryRowsExposeProcessAndSummary()
    {
        var owners = new FakeOwners();
        owners.Entries.Add(new ConnectionOwnerEntry(
            ProtocolId.Tcp,
            IPAddress.Parse("10.0.0.1"),
            12345,
            IPAddress.Parse("10.0.0.2"),
            80,
            4242));
        var catalog = new FakeCatalog();
        catalog.Processes.Add(new RunningProcessInfo(4242, "curl.exe", @"C:\Tools\curl.exe"));
        var frames = new[]
        {
            new RawPacket(PcapFixture.HttpGetFrame(), LinkType: 1, Timestamp: BaseTime),
            new RawPacket(PcapFixture.DnsQueryFrame(), LinkType: 1, Timestamp: BaseTime.AddMilliseconds(5)),
        };
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)),
            applications: catalog,
            connectionOwners: owners);
        var plan = new CaptureSessionPlan(
            CaptureMode.Interface,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(Interfaces: [new InterfaceSelector("id-wifi", "Wi-Fi")]),
            "nic-owner");
        var handle = await host.Capture.StartAsync(plan, CancellationToken.None);

        var page = await host.QueryUseCase().ExecuteAsync(handle.SessionId, null, 10, CancellationToken.None);

        Assert.True(page.IsSuccess);
        var rows = page.Value!.Items;
        Assert.Equal(2, rows.Count);
        var http = rows[0];
        Assert.Equal("curl.exe", http.ProcessName);
        Assert.Equal(4242, http.Pid);
        Assert.Equal("high", http.OwnerKey);
        Assert.Equal(@"C:\Tools\curl.exe", http.ProcessPath);
        Assert.Equal("GET", http.HttpMethod);
        Assert.Equal("example.com", http.HttpHost);
        Assert.Equal("10.0.0.1", http.SrcIp);
        Assert.False(string.IsNullOrWhiteSpace(http.InfoText));

        var dns = rows[1];
        Assert.Null(dns.ProcessName);
        Assert.Null(dns.OwnerKey);
        Assert.Equal("example.com", dns.DnsQuery);
        Assert.Null(dns.HttpMethod);
    }

    private static async Task<List<RawPacket>> ReadAllAsync(NicAttributionSource source)
    {
        var list = new List<RawPacket>();
        await foreach (var packet in source.ReadAsync(CancellationToken.None))
        {
            list.Add(packet);
        }

        return list;
    }

    private sealed class FakeOwners : IConnectionOwnerProvider
    {
        public List<ConnectionOwnerEntry> Entries { get; } = [];

        public int SnapshotCalls { get; private set; }

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<ConnectionOwnerEntry> Snapshot(bool forceRefresh = false)
        {
            SnapshotCalls++;
            return [.. Entries];
        }
    }

    private sealed class FakeCatalog : IApplicationCatalog
    {
        public List<RunningProcessInfo> Processes { get; } = [];

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<RunningProcessInfo> ListProcesses() => [.. Processes];

        public RunningProcessInfo? TryDescribe(int pid) => Processes.FirstOrDefault(item => item.Pid == pid);
    }

    private sealed class DelegateSourceFactory : ICaptureSourceFactory
    {
        private readonly Func<ICaptureSource> _create;

        public DelegateSourceFactory(CaptureSourceKind kind, Func<ICaptureSource> create)
        {
            Kind = kind;
            _create = create;
        }

        public CaptureSourceKind Kind { get; }

        public bool Supports(CaptureOpenOptions options) => true;

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public CaptureCapabilities ProbeCapabilities() => new(SupportsKernelFilter: true);

        public ICaptureSource Create() => _create();
    }

    private sealed class FiniteSource : ICaptureSource
    {
        private readonly IReadOnlyList<RawPacket> _frames;

        public FiniteSource(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => ValueTask.CompletedTask;

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var frame in _frames)
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                yield return frame;
            }
        }

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask PauseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask ResumeAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask SetKernelFilterAsync(string? bpf, CancellationToken ct) => ValueTask.CompletedTask;

        public CaptureStatisticsSnapshot GetStatistics() => new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
