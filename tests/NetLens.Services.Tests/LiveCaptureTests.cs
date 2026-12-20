namespace NetLens.Services.Tests;

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Capture;
using Xunit;

/// <summary>
/// 实时抓包相关服务测试：<see cref="NetworkInterfaceService"/> 选择器解析、<see cref="StartCaptureUseCase"/> 校验与编排、
/// <see cref="CaptureService"/> 的定时刷新（FlushInterval）与取消后正常收尾。
/// </summary>
public sealed class LiveCaptureTests
{
    private static readonly NetworkInterfaceInfo Wifi = new("id-eth", "Ethernet", "Intel", IsLoopback: false, IsUp: true, Addresses: ["10.0.0.2"]);
    private static readonly NetworkInterfaceInfo Loopback = new("id-loop", "Loopback", null, IsLoopback: true, IsUp: true, Addresses: ["127.0.0.1"]);
    private static readonly NetworkInterfaceInfo Down = new("id-down", "Wi-Fi 6E", null, IsLoopback: false, IsUp: false, Addresses: []);

    [Fact]
    public void NetworkInterfaceService_List_DistinguishesUnavailableAndEmpty()
    {
        var unavailable = new NetworkInterfaceService(new FakeInterfaces(available: false, reason: "未检测到 Npcap", []));
        var listing = unavailable.List();
        Assert.False(listing.Available);
        Assert.Equal("未检测到 Npcap", listing.UnavailableReason);
        Assert.Empty(listing.Interfaces);

        var resolve = unavailable.Resolve(null);
        Assert.False(resolve.IsSuccess);
        Assert.Equal("capture.interface.unavailable", resolve.Error!.Code);
        Assert.Equal(ErrorKind.Unsupported, resolve.Error.Kind);
        Assert.NotNull(resolve.Error.Hint);

        var empty = new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, []));
        Assert.True(empty.List().Available);
        var none = empty.Resolve("1");
        Assert.False(none.IsSuccess);
        Assert.Equal("capture.interface.none", none.Error!.Code);
        Assert.Equal(ErrorKind.NotFound, none.Error.Kind);
    }

    [Fact]
    public void NetworkInterfaceService_List_ConvertsProviderNetLensExceptionToUnavailable()
    {
        var service = new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, []) { ThrowOnList = new NetLensException(new ErrorInfo(ErrorKind.Network, "capture.live.enumerate_failed", "枚举失败")) });

        var listing = service.List();

        Assert.False(listing.Available);
        Assert.Equal("枚举失败", listing.UnavailableReason);
    }

    [Theory]
    [InlineData(null, "id-eth")]
    [InlineData("", "id-eth")]
    [InlineData("auto", "id-eth")]
    [InlineData("1", "id-eth")]
    [InlineData("2", "id-loop")]
    [InlineData("id-eth", "id-eth")]
    [InlineData("ID-LOOP", "id-loop")]
    [InlineData("ethernet", "id-eth")]
    [InlineData("eth", "id-eth")]
    [InlineData("Wi-Fi", "id-down")]
    public void NetworkInterfaceService_Resolve_SelectsExpectedInterface(string? selector, string expectedId)
    {
        var service = new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi, Loopback, Down], primary: "id-eth"));

        var result = service.Resolve(selector);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(expectedId, result.Value!.Id);
    }

    [Fact]
    public void NetworkInterfaceService_Resolve_DetectPrimaryFallsBackToFirstUpNonLoopback()
    {
        var service = new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Down, Loopback, Wifi], primary: "missing-id"));

        var result = service.Resolve("auto");

        Assert.True(result.IsSuccess);
        Assert.Equal(Wifi.Id, result.Value!.Id);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("4")]
    [InlineData("no-such-nic")]
    public void NetworkInterfaceService_Resolve_OutOfRangeOrUnknown_ReturnsNotFound(string selector)
    {
        var service = new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi, Loopback, Down]));

        var result = service.Resolve(selector);

        Assert.False(result.IsSuccess);
        Assert.Equal("capture.interface.not_found", result.Error!.Code);
        Assert.Equal(ErrorKind.NotFound, result.Error.Kind);
    }

    [Fact]
    public void NetworkInterfaceService_Resolve_AmbiguousSubstring_ReturnsValidationWithCandidates()
    {
        var a = new NetworkInterfaceInfo("id-a", "Wi-Fi 6E AX210", null, false, true, []);
        var b = new NetworkInterfaceInfo("id-b", "Wi-Fi Direct Virtual Adapter", null, false, true, []);
        var service = new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [a, b]));

        var result = service.Resolve("wi-fi");

        Assert.False(result.IsSuccess);
        Assert.Equal("capture.interface.ambiguous", result.Error!.Code);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
        Assert.Contains("Wi-Fi 6E AX210", result.Error.Message);
        Assert.Contains("Wi-Fi Direct Virtual Adapter", result.Error.Message);
    }

    [Fact]
    public async Task ListNetworkInterfacesUseCase_MapsItemsAndAvailability()
    {
        using var host = new TestHost();
        var available = new ListNetworkInterfacesUseCase(
            new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi, Loopback])),
            host.Runner);

        var listing = await available.ExecuteAsync(CancellationToken.None);
        Assert.True(listing.IsSuccess);
        Assert.True(listing.Value!.Available);
        Assert.Equal(2, listing.Value.Items.Count);
        Assert.Equal(["10.0.0.2"], listing.Value.Items[0].Addresses);
        Assert.True(listing.Value.Items[1].IsLoopback);

        var unavailable = new ListNetworkInterfacesUseCase(
            new NetworkInterfaceService(new FakeInterfaces(available: false, reason: "no driver", [])),
            host.Runner);
        var failed = await unavailable.ExecuteAsync(CancellationToken.None);
        Assert.True(failed.IsSuccess);
        Assert.False(failed.Value!.Available);
        Assert.Equal("no driver", failed.Value.UnavailableReason);
        Assert.Empty(failed.Value.Items);
    }

    [Theory]
    [InlineData(10, null, null, "app.capture.invalid_snaplen")]
    [InlineData(262145, null, null, "app.capture.invalid_snaplen")]
    [InlineData(262144, 0L, null, "app.capture.invalid_duration")]
    [InlineData(262144, -5L, null, "app.capture.invalid_duration")]
    [InlineData(262144, null, 0L, "app.capture.invalid_max_packets")]
    [InlineData(262144, null, -3L, "app.capture.invalid_max_packets")]
    public async Task StartCaptureUseCase_ValidatesRanges(int snapLen, long? durationTicks, long? maxPackets, string expectedCode)
    {
        using var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource([])));
        var useCase = new StartCaptureUseCase(host.Capture, host.Sessions, new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Loopback])), host.Runner);
        var request = new StartCaptureRequestDto(
            SnapLen: snapLen,
            Duration: durationTicks is { } ticks ? TimeSpan.FromTicks(ticks) : null,
            MaxPackets: maxPackets);

        var result = await useCase.ExecuteAsync(request, null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(expectedCode, result.Error!.Code);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
    }

    [Fact]
    public async Task StartCaptureUseCase_MissingInterface_ReturnsNotFound()
    {
        using var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource([])));
        var useCase = new StartCaptureUseCase(host.Capture, host.Sessions, new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [])), host.Runner);

        var result = await useCase.ExecuteAsync(new StartCaptureRequestDto(Interface: "1"), null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("capture.interface.none", result.Error!.Code);
    }

    [Fact]
    public async Task StartCaptureUseCase_HappyPath_WritesSessionStreamsPacketsAndExportsPcapng()
    {
        using var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource([Frame(0), Frame(1)])));
        var provider = new FakeInterfaces(available: true, reason: null, [Wifi, Loopback]);
        var useCase = new StartCaptureUseCase(host.Capture, host.Sessions, new NetworkInterfaceService(provider), host.Runner);
        var outputPath = Path.Combine(Path.GetTempPath(), $"netlens-live-{Guid.NewGuid():N}.pcapng");
        var observed = new List<PacketRecord>();
        try
        {
            var request = new StartCaptureRequestDto(
                Interface: "2",
                SessionName: "live-test",
                BpfFilter: " tcp ",
                SnapLen: 262144,
                Promiscuous: true,
                MaxPackets: 10,
                OutputFile: outputPath);

            var result = await useCase.ExecuteAsync(request, record => observed.Add(record), CancellationToken.None);

            Assert.True(result.IsSuccess, result.Error?.Message);
            var dto = result.Value!;
            Assert.Equal(1, dto.SessionId);
            Assert.Equal("live-test", dto.Name);
            Assert.Equal(CaptureMode.Interface, dto.Mode);
            Assert.Equal(CaptureSourceKind.Pcap, dto.SourceKind);
            Assert.Equal("Loopback", dto.InterfaceName);
            Assert.Equal(2, dto.PacketCount);
            Assert.True(dto.ByteCount > 0);
            Assert.True(dto.ElapsedSeconds >= 0);
            Assert.Equal(outputPath, dto.OutputFile);
            Assert.True(dto.ExportedBytes > 0);
            Assert.Equal(new FileInfo(outputPath).Length, dto.ExportedBytes);

            Assert.Equal(2, observed.Count);
            Assert.All(observed, record => Assert.Null(record.Buffer));

            var session = await host.Sessions.GetAsync(dto.SessionId, CancellationToken.None);
            Assert.NotNull(session);
            Assert.Equal(SessionState.Closed, session!.State);
            Assert.Equal(2, session.PacketCount);
        }
        finally
        {
            File.Delete(outputPath);
        }
    }

    [Fact]
    public async Task StartCaptureUseCase_DefaultSessionName_UsesInterfaceName()
    {
        using var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource([Frame(0)])));
        var useCase = new StartCaptureUseCase(host.Capture, host.Sessions, new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi])), host.Runner);

        var result = await useCase.ExecuteAsync(new StartCaptureRequestDto(Interface: "auto", SessionName: "  "), null, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.StartsWith("live-Ethernet-", result.Value!.Name);
        Assert.Null(result.Value.OutputFile);
        Assert.Equal(0, result.Value.ExportedBytes);
    }

    [Fact]
    public async Task CaptureService_FlushInterval_FlushesSparsePacketBeforeNextArrival()
    {
        using var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.RawSocket, () => new SlowSecondPacketSource(600)));
        var times = new List<long>();
        var clock = Stopwatch.StartNew();
        var plan = new CaptureSessionPlan(
            CaptureMode.Interface,
            CaptureSourceKind.RawSocket,
            new CaptureOpenOptions(),
            "slow-sparse",
            BatchMax: 256,
            FlushInterval: TimeSpan.FromMilliseconds(50));

        var handle = await host.Capture.StartAsync(
            plan,
            CancellationToken.None,
            record =>
            {
                _ = record;
                times.Add(clock.ElapsedMilliseconds);
            });

        Assert.True(handle.SessionId > 0);
        Assert.Equal(2, times.Count);
        Assert.True(times[0] < 400, $"首个稀疏包应在间隔刷新内到达，实际 {times[0]} ms");
        Assert.True(times[1] >= 550, $"第二个包应在其到达后回调，实际 {times[1]} ms");
        var session = await host.Sessions.GetAsync(handle.SessionId, CancellationToken.None);
        Assert.Equal(2, session!.PacketCount);
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task CaptureService_Cancellation_CompletesSessionNormallyWithCapturedPackets()
    {
        using var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.RawSocket, () => new EndlessSlowSource(15)));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(220));
        var observed = new List<PacketRecord>();
        var plan = new CaptureSessionPlan(
            CaptureMode.Interface,
            CaptureSourceKind.RawSocket,
            new CaptureOpenOptions(),
            "live-cancel",
            BatchMax: 4,
            FlushInterval: TimeSpan.FromMilliseconds(40));

        // 取消应走“正常收尾”路径：不抛 OperationCanceledException，已捕获数据落库并完成会话。
        var handle = await host.Capture.StartAsync(plan, cts.Token, record => observed.Add(record));

        Assert.True(cts.IsCancellationRequested);
        Assert.True(handle.SessionId > 0);
        Assert.NotEmpty(observed);
        Assert.All(observed, record => Assert.Null(record.Buffer));
        var session = await host.Sessions.GetAsync(handle.SessionId, CancellationToken.None);
        Assert.NotNull(session);
        Assert.Equal(SessionState.Closed, session!.State);
        Assert.Equal(observed.Count, session.PacketCount);
        Assert.True(session.ByteCount > 0);
    }

    private static RawPacket Frame(int index) =>
        new(
            PcapFixture.HttpGetFrame(),
            LinkType: 1,
            Timestamp: new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero).AddMilliseconds(index * 10),
            SourceKind: CaptureSourceKind.Pcap);

    private sealed class FakeInterfaces : INetworkInterfaceProvider
    {
        private readonly bool _available;
        private readonly string? _reason;
        private readonly IReadOnlyList<NetworkInterfaceInfo> _items;
        private readonly string? _primary;

        public FakeInterfaces(bool available, string? reason, IReadOnlyList<NetworkInterfaceInfo> items, string? primary = null)
        {
            _available = available;
            _reason = reason;
            _items = items;
            _primary = primary;
        }

        public NetLensException? ThrowOnList { get; init; }

        public bool IsAvailable(out string? reason)
        {
            reason = _reason;
            return _available;
        }

        public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces()
        {
            if (ThrowOnList is not null)
            {
                throw ThrowOnList;
            }

            return _items;
        }

        public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId) => [];

        public string? DetectPrimaryInterface() => _primary;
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

    private abstract class FakeSourceBase : ICaptureSource
    {
        public CaptureSourceKind Kind => CaptureSourceKind.RawSocket;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public abstract IAsyncEnumerable<RawPacket> ReadAsync(CancellationToken ct);
    }

    private sealed class FiniteSource : FakeSourceBase
    {
        private readonly IReadOnlyList<RawPacket> _frames;

        public FiniteSource(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public override async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var frame in _frames)
            {
                await Task.Yield();
                yield return frame;
            }
        }
    }

    private sealed class SlowSecondPacketSource : FakeSourceBase
    {
        private readonly int _delayMs;

        public SlowSecondPacketSource(int delayMs) => _delayMs = delayMs;

        public override async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            yield return Frame(0);
            await Task.Delay(_delayMs, CancellationToken.None).ConfigureAwait(false);
            yield return Frame(1);
        }
    }

    private sealed class EndlessSlowSource : FakeSourceBase
    {
        private readonly int _delayMs;

        public EndlessSlowSource(int delayMs) => _delayMs = delayMs;

        public override async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            var index = 0;
            while (true)
            {
                if (ct.IsCancellationRequested)
                {
                    yield break;
                }

                yield return Frame(index++);
                await Task.Delay(_delayMs, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
