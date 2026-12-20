namespace NetLens.Services.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using NetLens.Services.Capture;
using Xunit;

/// <summary>
/// ETW 归属兜底测试（主文档 §21.4.3）：
/// ① Win32 互操作结构尺寸与 x64 定义一致；② TcpIp 事件解码（IPv4/IPv6 连接/接受/收发）；
/// ③ 时间窗表的命中、过期、容量淘汰、字段校验与 IPv4-mapped 归一；
/// ④ AppScopeFilter 在连接表未命中时由 ETW 时间窗兜底（Inferred），连接表命中仍优先（High），ETW 异常不影响过滤；
/// ⑤ CaptureService 端到端启用/降级与归属落库。
/// </summary>
public sealed class EtwAttributionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(300, "chrome.exe", @"C:\Other\chrome.exe", T0, 1);

    [Fact]
    public void EtwNativeLayout_MatchesWindowsX64Definitions()
    {
        if (IntPtr.Size != 8)
        {
            return;
        }

        // 与 evntrace.h x64 布局逐一对照（Compute 过程见 EtwNative.cs 注释）。
        Assert.Equal(48, Marshal.SizeOf<EventTraceHeader>());
        Assert.Equal(88, Marshal.SizeOf<EventTrace>());
        Assert.Equal(120, Marshal.SizeOf<EventTraceProperties>());
        Assert.Equal(280, Marshal.SizeOf<TraceLogfileHeader>());
        Assert.Equal(448, Marshal.SizeOf<EventTraceLogfileW>());
        Assert.Equal(120, EtwNative.PropertiesSize);
        Assert.Equal(0x10000u, EtwNative.EnableNetworkTcpIp);
        Assert.Equal(0x100u, EtwNative.RealTimeMode);
    }

    [Fact]
    public void EtwTcpIpEventDecoder_DecodesIpv4AndIpv6Events_AndRejectsInvalid()
    {
        var src4 = IPAddress.Parse("10.0.0.1").GetAddressBytes();
        var dst4 = IPAddress.Parse("10.0.0.9").GetAddressBytes();
        var sentinelTime = T0.AddSeconds(3);

        // IPv4 Connect(12)：TcpIp_TypeGroup2，44 字节；可确定传输层 TCP。
        var connect = BuildIpv4Event(44, 300, src4, dst4, sport: 34567, dport: 443);
        Assert.True(EtwTcpIpEventDecoder.TryDecode(12, connect, sentinelTime, out var decoded));
        Assert.Equal(ProtocolId.Tcp, decoded!.Transport);
        Assert.Equal(300, decoded.Pid);
        Assert.Equal(IPAddress.Parse("10.0.0.1"), decoded.LocalAddress);
        Assert.Equal(34567, decoded.LocalPort);
        Assert.Equal(IPAddress.Parse("10.0.0.9"), decoded.RemoteAddress);
        Assert.Equal(443, decoded.RemotePort);
        Assert.Equal(sentinelTime, decoded.Timestamp);

        // IPv4 Send(10)：TcpIp_SendIPV4，36 字节；不区分传输层 → Unknown 通配。
        var send = BuildIpv4Event(36, 301, src4, dst4, sport: 53000, dport: 53);
        Assert.True(EtwTcpIpEventDecoder.TryDecode(10, send, sentinelTime, out var sendEvt));
        Assert.Equal(ProtocolId.Unknown, sendEvt!.Transport);
        Assert.Equal(301, sendEvt.Pid);
        Assert.Equal(53, sendEvt.RemotePort);

        // IPv4 Receive(11)：TcpIp_TypeGroup1，28 字节。
        var recv = BuildIpv4Event(28, 302, src4, dst4, sport: 80, dport: 40000);
        Assert.True(EtwTcpIpEventDecoder.TryDecode(11, recv, sentinelTime, out var recvEvt));
        Assert.Equal(ProtocolId.Unknown, recvEvt!.Transport);
        Assert.Equal(302, recvEvt.Pid);

        // IPv6 Connect(28)：TcpIp_TypeGroup4，68 字节。
        var src6 = IPAddress.Parse("2001:db8::1").GetAddressBytes();
        var dst6 = IPAddress.Parse("2001:db8::2").GetAddressBytes();
        var connect6 = BuildIpv6Event(68, 400, src6, dst6, sport: 45678, dport: 443);
        Assert.True(EtwTcpIpEventDecoder.TryDecode(28, connect6, sentinelTime, out var decoded6));
        Assert.Equal(ProtocolId.Tcp, decoded6!.Transport);
        Assert.Equal(400, decoded6.Pid);
        Assert.Equal(IPAddress.Parse("2001:db8::1"), decoded6.LocalAddress);
        Assert.Equal(45678, decoded6.LocalPort);
        Assert.Equal(IPAddress.Parse("2001:db8::2"), decoded6.RemoteAddress);
        Assert.Equal(443, decoded6.RemotePort);

        // IPv6 Recv(27)：TcpIp_TypeGroup3，52 字节。
        var recv6 = BuildIpv6Event(52, 401, src6, dst6, sport: 443, dport: 50000);
        Assert.True(EtwTcpIpEventDecoder.TryDecode(27, recv6, sentinelTime, out var recvEvt6));
        Assert.Equal(ProtocolId.Unknown, recvEvt6!.Transport);
        Assert.Equal(401, recvEvt6.Pid);

        // 无效输入：类型不支持、长度不足、PID 0、端口 0、通配地址均返回 false 且不抛异常。
        Assert.False(EtwTcpIpEventDecoder.IsSupported(99));
        Assert.False(EtwTcpIpEventDecoder.TryDecode(99, connect, sentinelTime, out _));
        Assert.False(EtwTcpIpEventDecoder.TryDecode(12, connect.AsSpan(0, 19), sentinelTime, out _));
        Assert.False(EtwTcpIpEventDecoder.TryDecode(12, BuildIpv4Event(44, 0, src4, dst4, 34567, 443), sentinelTime, out _));
        Assert.False(EtwTcpIpEventDecoder.TryDecode(12, BuildIpv4Event(44, 300, src4, dst4, 0, 443), sentinelTime, out _));
        Assert.False(EtwTcpIpEventDecoder.TryDecode(12, BuildIpv4Event(44, 300, IPAddress.Any.GetAddressBytes(), dst4, 34567, 443), sentinelTime, out _));
    }

    [Fact]
    public void EtwOwnerWindow_ResolvesWithinWindow_Expires_EvictsOldest_AndNormalizesMappedAddresses()
    {
        var window = new EtwOwnerWindow(capacity: 4, windowMs: 500);
        window.Add(Event(300, "10.0.0.1", 34567, "10.0.0.9", 443, ProtocolId.Tcp), observedAtMs: 1000);

        var outbound = Endpoints(ProtocolId.Tcp, "10.0.0.1", 34567, "10.0.0.9", 443);
        Assert.True(window.TryResolve(outbound, sourceSide: true, nowMs: 1000, out var pid));
        Assert.Equal(300, pid);
        Assert.True(window.TryResolve(outbound, sourceSide: true, nowMs: 1500, out pid));
        Assert.Equal(300, pid);
        Assert.False(window.TryResolve(outbound, sourceSide: true, nowMs: 1501, out pid));
        Assert.Equal(0, pid);

        // 通配传输层（send/recv 事件记为 Unknown）：TCP/UDP 包均可命中。
        window.Add(Event(301, "10.0.0.1", 53000, "8.8.8.8", 53, ProtocolId.Unknown), observedAtMs: 2000);
        var udp = Endpoints(ProtocolId.Udp, "10.0.0.1", 53000, "8.8.8.8", 53);
        Assert.True(window.TryResolve(udp, sourceSide: true, nowMs: 2100, out pid));
        Assert.Equal(301, pid);

        // 入站（accept）事件：包目的端是本机服务端，按 sourceSide=false 查询。
        window.Add(Event(500, "10.0.0.1", 80, "10.0.0.2", 50000, ProtocolId.Tcp), observedAtMs: 3000);
        var inbound = Endpoints(ProtocolId.Tcp, "10.0.0.2", 50000, "10.0.0.1", 80);
        Assert.True(window.TryResolve(inbound, sourceSide: false, nowMs: 3100, out pid));
        Assert.Equal(500, pid);
        Assert.False(window.TryResolve(inbound, sourceSide: true, nowMs: 3100, out _));

        // IPv4-mapped IPv6 事件与 IPv4 端点按归一后的地址匹配。
        window.Add(
            new NetworkOwnerEvent(ProtocolId.Tcp, IPAddress.Parse("::ffff:10.0.0.5"), 41000, IPAddress.Parse("::ffff:10.0.0.6"), 443, 600, T0),
            observedAtMs: 4000);
        var v4 = Endpoints(ProtocolId.Tcp, "10.0.0.5", 41000, "10.0.0.6", 443);
        Assert.True(window.TryResolve(v4, sourceSide: true, nowMs: 4100, out pid));
        Assert.Equal(600, pid);

        // 字段非法事件被忽略并计数。
        var ignoredBefore = window.IgnoredCount;
        window.Add(new NetworkOwnerEvent(ProtocolId.Tcp, IPAddress.Any, 0, IPAddress.Parse("10.0.0.9"), 443, 0, T0), 5000);
        window.Add(new NetworkOwnerEvent(ProtocolId.Icmp, IPAddress.Parse("10.0.0.1"), 1, IPAddress.Parse("10.0.0.9"), 1, 300, T0), 5000);
        Assert.Equal(ignoredBefore + 2, window.IgnoredCount);
    }

    [Fact]
    public void EtwOwnerWindow_WhenFull_PrunesExpiredFirst_ThenEvictsOldest()
    {
        var window = new EtwOwnerWindow(capacity: 2, windowMs: 500);
        window.Add(Event(300, "10.0.0.1", 40001, "10.0.0.9", 443, ProtocolId.Tcp), observedAtMs: 0);
        window.Add(Event(301, "10.0.0.1", 40002, "10.0.0.9", 443, ProtocolId.Tcp), observedAtMs: 1);
        window.Add(Event(302, "10.0.0.1", 40003, "10.0.0.9", 443, ProtocolId.Tcp), observedAtMs: 2);

        Assert.Equal(2, window.Count);
        Assert.Equal(1, window.EvictedCount);
        Assert.False(window.TryResolve(Endpoints(ProtocolId.Tcp, "10.0.0.1", 40001, "10.0.0.9", 443), true, 2, out _));
        Assert.True(window.TryResolve(Endpoints(ProtocolId.Tcp, "10.0.0.1", 40002, "10.0.0.9", 443), true, 2, out var second));
        Assert.Equal(301, second);
        Assert.True(window.TryResolve(Endpoints(ProtocolId.Tcp, "10.0.0.1", 40003, "10.0.0.9", 443), true, 2, out var third));
        Assert.Equal(302, third);

        // 过期清理优先于淘汰：跳到窗口外后新增，过期项被清掉（不增加淘汰计数）。
        window.Add(Event(303, "10.0.0.1", 40004, "10.0.0.9", 443, ProtocolId.Tcp), observedAtMs: 10_000);
        Assert.Equal(1, window.Count);
        Assert.Equal(1, window.EvictedCount);
    }

    [Fact]
    public void AppScopeFilter_EtwFallback_ShortLivedConnectionMissingFromTable()
    {
        var catalog = new FakeApplications { Processes = { Chrome } };
        var owners = new FakeOwners();
        var etw = new FakeEtwSource();
        var scope = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.Zero, etw);

        // 首包：连接表为空 + ETW 尚无事件 → 未解析丢弃。
        var first = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, []), 0);
        Assert.Equal(AppFilterDecision.DropUnresolved, filter.Evaluate(first, out _));
        Assert.Equal(1, filter.UnresolvedCount);
        Assert.Equal(0, filter.EtwFallbackCount);

        // 内核事件到达（进程随后关闭连接、连接表快照始终缺失）：同流后续包由 ETW 时间窗兜底归属。
        etw.Enqueue(Event(300, "10.0.0.1", 34567, "10.0.0.9", 443, ProtocolId.Tcp));
        var second = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, [1, 2]), 1);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(second, out var ownership));
        Assert.NotNull(ownership);
        Assert.Equal(300, ownership!.Pid);
        Assert.Equal("chrome.exe", ownership.ProcessName);
        Assert.Equal(Chrome.Path, ownership.Path);
        Assert.Equal(AppIdentityFactory.Create(Chrome.Name, Chrome.Path), ownership.AppId);
        Assert.Equal(AppAttributionSource.EtwKernelNetwork, ownership.Source);
        Assert.Equal(AttributionConfidence.Inferred, ownership.Confidence);
        Assert.Equal(1, filter.EtwFallbackCount);
        Assert.Equal(1, filter.KeptCount);

        // 第三包命中归属历史缓存：保持 ETW 来源与 Inferred，不重复计入 ETW 兜底次数。
        var third = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, [3, 4, 5]), 2);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(third, out var cached));
        Assert.Equal(AppAttributionSource.EtwKernelNetwork, cached!.Source);
        Assert.Equal(AttributionConfidence.Inferred, cached.Confidence);
        Assert.Equal(1, filter.EtwFallbackCount);

        // 连接表命中优先于 ETW（即使 ETW 给出不同 PID），来源保持 WindowsTcpTable/High。
        owners.Entries.Add(new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 44444, IPAddress.Parse("10.0.0.4"), 443, 300));
        etw.Enqueue(Event(301, "10.0.0.1", 44444, "10.0.0.4", 443, ProtocolId.Tcp));
        var tableFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 4], 44444, 443, 1000, 0, 0x18, []), 3);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(tableFrame, out var tableOwnership));
        Assert.Equal(AppAttributionSource.WindowsTcpTable, tableOwnership!.Source);
        Assert.Equal(AttributionConfidence.High, tableOwnership.Confidence);
        Assert.Equal(300, tableOwnership.Pid);
        Assert.Equal(1, filter.EtwFallbackCount);
    }

    [Fact]
    public void AppScopeFilter_EtwDrainException_IsIsolatedAndOnlyDropsFallback()
    {
        var catalog = new FakeApplications { Processes = { Chrome } };
        var owners = new FakeOwners();
        var etw = new FakeEtwSource { ThrowOnDrain = true };
        var scope = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.Zero, etw);

        var unknown = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, []), 0);
        Assert.Equal(AppFilterDecision.DropUnresolved, filter.Evaluate(unknown, out _));
        Assert.True(etw.DrainCount > 0);

        // 连接表仍可正常归属（ETW 异常不影响主路径）。
        owners.Entries.Add(new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 44444, IPAddress.Parse("10.0.0.4"), 443, 300));
        var known = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 4], 44444, 443, 1000, 0, 0x18, []), 1);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(known, out var ownership));
        Assert.Equal(AppAttributionSource.WindowsTcpTable, ownership!.Source);
    }

    [Fact]
    public async Task CaptureService_WithEtwOwners_EnablesFallbackAndPersistsInferredOwnership()
    {
        var catalog = new FakeApplications { Processes = { Chrome } };
        var owners = new FakeOwners();
        var etw = new FakeEtwSource();
        var first = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, []), 0);
        var second = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 2000, 0, 0x18, []), 1);
        var source = new EtwSeedingSource(first, second, () => etw.Enqueue(Event(300, "10.0.0.1", 34567, "10.0.0.9", 443, ProtocolId.Tcp)));
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => source),
            applications: catalog,
            connectionOwners: owners,
            etwOwners: etw);
        var plan = new CaptureSessionPlan(
            CaptureMode.Application,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(Interfaces: [new InterfaceSelector("id-eth", "Ethernet")]),
            "etw-short-lived",
            BatchMax: 1,
            AppScope: new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]));

        var handle = await host.Capture.StartAsync(plan, CancellationToken.None);

        Assert.Equal(1, etw.StartCount);
        Assert.Equal(1, etw.StopCount);
        var packets = new List<PacketRecord>();
        await foreach (var packet in host.Store.QueryPacketsAsync(new PacketQuery(handle.SessionId), CancellationToken.None))
        {
            packets.Add(packet);
        }

        // 首包在事件到达前被丢弃；次包由 ETW 兜底保留并成为会话第 1 个包。
        var kept = Assert.Single(packets);
        Assert.Equal(1, kept.Sequence);
        Assert.NotNull(kept.Ownership);
        Assert.Equal(300, kept.Ownership!.Pid);
        Assert.Equal(AppAttributionSource.EtwKernelNetwork, kept.Ownership.Source);
        Assert.Equal(AttributionConfidence.Inferred, kept.Ownership.Confidence);
    }

    [Fact]
    public async Task CaptureService_WithUnavailableEtw_DegradesToConnectionTableOnly()
    {
        var catalog = new FakeApplications { Processes = { Chrome } };
        var owners = new FakeOwners
        {
            Entries = { new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 34567, IPAddress.Parse("10.0.0.9"), 443, 300) },
        };
        var etw = new FakeEtwSource { Available = false, Reason = "ETW 归属兜底需要管理员权限（测试桩）" };
        var frame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, []), 0);
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new EtwSeedingSource(frame, seed: null)),
            applications: catalog,
            connectionOwners: owners,
            etwOwners: etw);
        var plan = new CaptureSessionPlan(
            CaptureMode.Application,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(Interfaces: [new InterfaceSelector("id-eth", "Ethernet")]),
            "etw-unavailable",
            BatchMax: 1,
            AppScope: new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]));

        var handle = await host.Capture.StartAsync(plan, CancellationToken.None);

        Assert.Equal(0, etw.StartCount);
        Assert.Equal(0, etw.StopCount);
        var packets = new List<PacketRecord>();
        await foreach (var packet in host.Store.QueryPacketsAsync(new PacketQuery(handle.SessionId), CancellationToken.None))
        {
            packets.Add(packet);
        }

        var kept = Assert.Single(packets);
        Assert.Equal(AppAttributionSource.WindowsTcpTable, kept.Ownership!.Source);
        Assert.Equal(AttributionConfidence.High, kept.Ownership.Confidence);
    }

    [Fact]
    public void WindowsEtwNetworkOwnerSource_UnavailableState_IsReportedAndStopIsIdempotent()
    {
        using var source = new WindowsEtwNetworkOwnerSource();
        var available = source.IsAvailable(out var reason);
        if (!available)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason));
        }

        // 未开始采集时拉取为空、停止幂等且不抛异常。
        Assert.Empty(source.DrainEvents());
        source.Stop();
        source.Stop();
        Assert.Equal(0, source.BufferedCount);
    }

    private static NetworkOwnerEvent Event(int pid, string local, int localPort, string remote, int remotePort, ProtocolId transport) =>
        new(transport, IPAddress.Parse(local), localPort, IPAddress.Parse(remote), remotePort, pid, T0);

    private static PacketEndpoints Endpoints(ProtocolId transport, string src, int srcPort, string dst, int dstPort) =>
        new(transport, IPAddress.Parse(src), srcPort, IPAddress.Parse(dst), dstPort);

    private static RawPacket Frame(byte[] frame, int index) =>
        new(frame, LinkType: 1, Timestamp: T0.AddMilliseconds(index * 10), SourceKind: CaptureSourceKind.Pcap);

    private static byte[] BuildIpv4Event(int length, int pid, byte[] src, byte[] dst, int sport, int dport)
    {
        var data = new byte[length];
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0), pid);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 40);
        dst.CopyTo(data.AsSpan(8, 4));
        src.CopyTo(data.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16, 2), (ushort)dport);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18, 2), (ushort)sport);
        return data;
    }

    private static byte[] BuildIpv6Event(int length, int pid, byte[] src, byte[] dst, int sport, int dport)
    {
        var data = new byte[length];
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0), pid);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 40);
        dst.CopyTo(data.AsSpan(8, 16));
        src.CopyTo(data.AsSpan(24, 16));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40, 2), (ushort)dport);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42, 2), (ushort)sport);
        return data;
    }

    private sealed class FakeApplications : IApplicationCatalog
    {
        public List<RunningProcessInfo> Processes { get; } = [];

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<RunningProcessInfo> ListProcesses() => [.. Processes];
    }

    private sealed class FakeOwners : IConnectionOwnerProvider
    {
        public List<ConnectionOwnerEntry> Entries { get; } = [];

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<ConnectionOwnerEntry> Snapshot(bool forceRefresh = false) => [.. Entries];
    }

    private sealed class FakeEtwSource : IEtwNetworkOwnerSource
    {
        private readonly Queue<NetworkOwnerEvent> _queue = new();

        public bool Available { get; set; } = true;

        public string? Reason { get; set; }

        public bool ThrowOnDrain { get; set; }

        public int StartCount { get; private set; }

        public int StopCount { get; private set; }

        public int DrainCount { get; private set; }

        public bool IsAvailable(out string? reason)
        {
            reason = Reason;
            return Available;
        }

        public bool Start(out string? reason)
        {
            StartCount++;
            if (!Available)
            {
                reason = Reason ?? "不可用";
                return false;
            }

            reason = null;
            return true;
        }

        public IReadOnlyList<NetworkOwnerEvent> DrainEvents()
        {
            DrainCount++;
            if (ThrowOnDrain)
            {
                throw new InvalidOperationException("模拟 ETW 拉取异常");
            }

            if (_queue.Count == 0)
            {
                return Array.Empty<NetworkOwnerEvent>();
            }

            var list = _queue.ToArray();
            _queue.Clear();
            return list;
        }

        public void Stop() => StopCount++;

        public void Enqueue(NetworkOwnerEvent evt) => _queue.Enqueue(evt);
    }

    /// <summary>逐包交付的假源：首包交付后（批大小 1 已落库）再注入 ETW 事件，再交付第二包，模拟“快照漏掉的短连接”。</summary>
    private sealed class EtwSeedingSource : ICaptureSource
    {
        private readonly RawPacket _first;
        private readonly RawPacket? _second;
        private readonly Action? _seed;

        public EtwSeedingSource(RawPacket first, RawPacket? second = null, Action? seed = null)
        {
            _first = first;
            _second = second;
            _seed = seed;
        }

        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => ValueTask.CompletedTask;

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            yield return _first;
            if (_second is null)
            {
                yield break;
            }

            _seed?.Invoke();
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            yield return _second.Value;
        }

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask PauseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask ResumeAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask SetKernelFilterAsync(string? bpf, CancellationToken ct) => ValueTask.CompletedTask;

        public CaptureStatisticsSnapshot GetStatistics() => new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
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
}
