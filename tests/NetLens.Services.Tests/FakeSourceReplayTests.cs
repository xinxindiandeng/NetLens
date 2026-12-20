namespace NetLens.Services.Tests;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Capture;
using Xunit;

/// <summary>LNK-02：用假源回放验证服务层与源实现解耦（源只输出 RawPacket）。</summary>
public sealed class FakeSourceReplayTests
{
    [Fact]
    public async Task Replay_FakeSource_FlowsThroughPipelineIntoStore()
    {
        var start = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var frames = new[]
        {
            new RawPacket(PcapFixture.HttpGetFrame(), LinkType: 1, Timestamp: start, SourceKind: CaptureSourceKind.RawSocket),
            new RawPacket(PcapFixture.DnsQueryFrame(), LinkType: 1, Timestamp: start.AddMilliseconds(5), SourceKind: CaptureSourceKind.RawSocket),
        };
        var factory = new FakeSourceFactory(frames);
        using var host = new TestHost(factory);

        var handle = await host.Capture.StartAsync(
            new CaptureSessionPlan(CaptureMode.Interface, CaptureSourceKind.RawSocket, new CaptureOpenOptions(), "fake-replay", BatchMax: 1),
            CancellationToken.None);

        var session = await host.Sessions.GetAsync(handle.SessionId, CancellationToken.None);
        Assert.NotNull(session);
        Assert.Equal(2, session!.PacketCount);
        Assert.Equal(SessionState.Closed, session.State);
        Assert.Equal(1, factory.CreateCount);

        var first = await host.Query.GetPacketAsync(1, CancellationToken.None);
        Assert.NotNull(first);
        Assert.Equal(CaptureSourceKind.RawSocket, first!.SourceKind);
        Assert.Equal(ProtocolId.Http1, first.AppProtocol);
    }

    [Fact]
    public async Task Start_MissingSourceFactory_ThrowsUnsupported()
    {
        using var host = new TestHost();
        var plan = new CaptureSessionPlan(CaptureMode.Interface, CaptureSourceKind.Driver, new CaptureOpenOptions(), "no-driver");
        var ex = await Assert.ThrowsAsync<NetLens.Kernel.Errors.NetLensException>(() => host.Capture.StartAsync(plan, CancellationToken.None));
        Assert.Equal("capture.source.unavailable", ex.Code);
        Assert.Equal(ErrorKind.Unsupported, ex.Error.Kind);
    }

    private sealed class FakeSourceFactory : ICaptureSourceFactory
    {
        private readonly IReadOnlyList<RawPacket> _frames;

        public FakeSourceFactory(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public int CreateCount { get; private set; }

        public CaptureSourceKind Kind => CaptureSourceKind.RawSocket;

        public bool Supports(CaptureOpenOptions options) => true;

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public CaptureCapabilities ProbeCapabilities() => new(SupportsKernelFilter: true);

        public ICaptureSource Create()
        {
            CreateCount++;
            return new FakeSource(_frames);
        }
    }

    private sealed class FakeSource : ICaptureSource
    {
        private readonly IReadOnlyList<RawPacket> _frames;
        private bool _opened;

        public FakeSource(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public CaptureSourceKind Kind => CaptureSourceKind.RawSocket;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
        {
            _opened = true;
            return ValueTask.CompletedTask;
        }

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            if (!_opened)
            {
                yield break;
            }

            foreach (var frame in _frames)
            {
                ct.ThrowIfCancellationRequested();
                yield return frame;
            }

            await Task.CompletedTask.ConfigureAwait(false);
        }

        public ValueTask CloseAsync(CancellationToken ct)
        {
            _opened = false;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
