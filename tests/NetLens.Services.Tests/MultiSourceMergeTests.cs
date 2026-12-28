namespace NetLens.Services.Tests;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Services.Capture;
using Xunit;

/// <summary>
/// 多源归并接入采集链路测试（F199）：<see cref="CaptureService.StartMultiSourceAsync"/> 把两路源归并进同一会话
/// （输出按时间戳有序、会话序号仍连续），以及 <see cref="MergedCaptureSource"/> 在迟到率超阈值时记 ATR-2004。
/// </summary>
public sealed class MultiSourceMergeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

    [Fact]
    public async Task StartMultiSource_MergesBothSourcesIntoOneOrderedSession()
    {
        using var host = new TestHost();

        // 两源各自有序、交叉乱序到达：归并后必须按时间戳升序，且会话序号连续。
        var first = new TimedSource([Frame(0), Frame(20)]);
        var second = new TimedSource([Frame(10), Frame(30)]);
        var observed = new List<PacketRecord>();
        var plan = new CaptureSessionPlan(
            CaptureMode.Interface,
            CaptureSourceKind.RawSocket,
            new CaptureOpenOptions(),
            "multi-merge",
            BatchMax: 16,
            FlushInterval: TimeSpan.FromMilliseconds(20));

        var handle = await host.Capture.StartMultiSourceAsync(
            plan,
            [first, second],
            // 水位取上限 100 ms：包间隔仅 10 ms，水位永远不会越过未到达的早包，
            // 归并顺序只由 Complete 冲刷决定，避免线程池抖动导致的偶发迟到包误判。
            TimeSpan.FromMilliseconds(100),
            CancellationToken.None,
            observed.Add);

        Assert.True(handle.SessionId > 0);
        Assert.Equal(
            new[] { T0, T0.AddMilliseconds(10), T0.AddMilliseconds(20), T0.AddMilliseconds(30) },
            observed.Select(record => record.Timestamp).ToArray());
        Assert.Equal(new long[] { 1, 2, 3, 4 }, observed.Select(record => record.Sequence).ToArray());
        Assert.All(observed, record => Assert.False(record.IsLateArrival));

        var session = await host.Sessions.GetAsync(handle.SessionId, CancellationToken.None);
        Assert.NotNull(session);
        Assert.Equal(4, session!.PacketCount);
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task StartMultiInterface_CreatesOneSourcePerInterfaceAndMergesThem()
    {
        var factory = new PerInterfaceFactory();
        using var host = new TestHost(extraFactory: factory);
        var observed = new List<PacketRecord>();
        var plan = new CaptureSessionPlan(
            CaptureMode.Interface,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(),
            "multi-iface",
            BatchMax: 16,
            FlushInterval: TimeSpan.FromMilliseconds(20));

        var handle = await host.Capture.StartMultiInterfaceAsync(
            plan,
            [new InterfaceSelector("if-a", "网卡A"), new InterfaceSelector("if-b", "网卡B")],
            TimeSpan.FromMilliseconds(20),
            CancellationToken.None,
            observed.Add);

        // 每张网卡各取一个新源，且各自收到带自己接口的打开参数（单句柄只能抓一张网卡的替代路径）。
        Assert.Equal("if-a,if-b", string.Join(",", factory.OpenedInterfaces));
        Assert.Equal(4, observed.Count);
        Assert.Equal("1,2,3,4", string.Join(",", observed.Select(record => record.Sequence)));
        var session = await host.Sessions.GetAsync(handle.SessionId, CancellationToken.None);
        Assert.Equal(4, session!.PacketCount);
    }

    [Fact]
    public async Task StartMultiInterface_RejectsMismatchedPerSourceOptions()
    {
        using var host = new TestHost(extraFactory: new PerInterfaceFactory());
        var plan = new CaptureSessionPlan(
            CaptureMode.Interface,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(),
            "multi-iface-mismatch",
            BatchMax: 16,
            FlushInterval: TimeSpan.FromMilliseconds(20));

        await Assert.ThrowsAsync<ArgumentException>(() => host.Capture.StartMultiInterfaceAsync(
            plan,
            [new InterfaceSelector("if-a", "网卡A")],
            null,
            CancellationToken.None,
            perSourceOptions: [new CaptureOpenOptions(), new CaptureOpenOptions()]));
    }

    [Fact]
    public void MergedCaptureSource_RejectsMismatchedPerSourceOptions()
    {
        Assert.Throws<ArgumentException>(() => new MergedCaptureSource(
            [new TimedSource([Frame(0)])],
            perSourceOptions: [new CaptureOpenOptions(), new CaptureOpenOptions()]));
    }

    [Fact]
    public async Task MergedCaptureSource_HotAddAndRemoveSource_KeepsStreaming()
    {
        // 初始源先给两个 0/10 ms 包（0 ms 包要等 10 ms 包推进水位才释放），随后持续空闲。
        var merged = new MergedCaptureSource([new BlockingSource(Frame(0), Frame(10))], TimeSpan.FromMilliseconds(5));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var received = new List<RawPacket>();
        var reader = Task.Run(
            async () =>
            {
                try
                {
                    await foreach (var packet in merged.ReadAsync(stop.Token))
                    {
                        lock (received)
                        {
                            received.Add(packet);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // 收尾取消：预期路径。
                }
            },
            TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => CountOf(received) >= 1);

        // 热加入：新源的 20/30 ms 包并入同一有序流（20 ms 包把缓冲里的 10 ms 包顶出来，30 ms 包再顶出 20 ms 包）。
        var hot = new BlockingSource(Frame(20), Frame(30));
        var handle = await merged.AddSourceAsync(hot, new CaptureOpenOptions(), stop.Token);
        Assert.Equal(1, handle);
        await WaitUntilAsync(() => CountOf(received) >= 3);
        Assert.Contains(Peek(received), packet => packet.Timestamp == T0.AddMilliseconds(20));

        // 热移除：找到即移除并真正关闭源；重复移除返回 false，读取循环仍在跑。
        Assert.True(await merged.RemoveSourceAsync(handle));
        Assert.True(hot.Closed);
        Assert.False(await merged.RemoveSourceAsync(handle));
        Assert.False(reader.IsCompleted);

        stop.Cancel();
        await reader;
    }

    [Fact]
    public async Task CaptureService_HotAddAndRemoveInterface_KeepsSessionRunning()
    {
        var factory = new BlockingInterfaceFactory();
        using var host = new TestHost(extraFactory: factory);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var plan = new CaptureSessionPlan(
            CaptureMode.Interface,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(),
            "multi-hot",
            BatchMax: 16,
            FlushInterval: TimeSpan.FromMilliseconds(20));
        var run = host.Capture.StartMultiInterfaceAsync(
            plan,
            [new InterfaceSelector("if-a", "网卡A"), new InterfaceSelector("if-b", "网卡B")],
            TimeSpan.FromMilliseconds(5),
            stop.Token);

        var sessionId = await WaitForOpenSessionAsync(host.Store);

        // 热加入第三张网卡：新源按该网卡自己的接口参数打开。
        var added = await AddWhenRunningAsync(host.Capture, sessionId, new InterfaceSelector("if-c", "网卡C"));
        Assert.True(added.IsSuccess, added.Error?.Message);
        lock (factory.Opened)
        {
            Assert.Contains("if-c", factory.Opened);
        }

        // 热移除第三张；不属于该会话的网卡返回 not_attached。
        Assert.True((await host.Capture.RemoveCaptureInterfaceAsync(sessionId, "if-c", TestContext.Current.CancellationToken)).IsSuccess);
        var unknown = await host.Capture.RemoveCaptureInterfaceAsync(sessionId, "if-c", TestContext.Current.CancellationToken);
        Assert.Equal("capture.multi.interface_not_attached", unknown.Error!.Code);

        // 允许移除到只剩一张，但最后一张必须拒绝（否则会话会被静默结束）。
        Assert.True((await host.Capture.RemoveCaptureInterfaceAsync(sessionId, "if-a", TestContext.Current.CancellationToken)).IsSuccess);
        var last = await host.Capture.RemoveCaptureInterfaceAsync(sessionId, "if-b", TestContext.Current.CancellationToken);
        Assert.Equal("capture.multi.last_interface", last.Error!.Code);
        Assert.False(run.IsCompleted);

        stop.Cancel();
        var handle = await run;
        var session = await host.Sessions.GetAsync(handle.SessionId, CancellationToken.None);
        Assert.Equal(SessionState.Closed, session!.State);

        // 会话结束后不再接受热增删。
        var afterStop = await host.Capture.AddCaptureInterfaceAsync(
            handle.SessionId,
            new InterfaceSelector("if-a", "网卡A"),
            TestContext.Current.CancellationToken);
        Assert.Equal("capture.multi.not_running", afterStop.Error!.Code);
    }

    [Fact]
    public async Task MergedCaptureSource_LogsAtr2004Warning_WhenLateRateExceedsThreshold()
    {
        // 600 个递增包先把已释放游标推到很高，随后 10 个极早时间戳包必然超水位迟到（10/610 ≈ 1.6% > 1%）。
        var frames = new List<RawPacket>(610);
        for (var i = 0; i < 600; i++)
        {
            frames.Add(Frame(i * 10));
        }

        for (var i = 0; i < 10; i++)
        {
            frames.Add(Frame(0));
        }

        var log = new CapturingLogSink();
        var merged = new MergedCaptureSource([new TimedSource(frames)], TimeSpan.FromMilliseconds(5), log);
        var ct = TestContext.Current.CancellationToken;
        var total = 0;
        var late = 0;
        await foreach (var packet in merged.ReadAsync(ct))
        {
            total++;
            if (packet.IsLateArrival)
            {
                late++;
            }
        }

        Assert.Equal(610, total);
        Assert.Equal(10, late);
        Assert.Equal(10, merged.Merger.LateArrivalCount);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.AttributionLateArrival && entry.Level == LogLevel.Warn);
    }

    // 构造带毫秒偏移的合法 Ethernet 帧（解析管线需要可识别的帧，才能正常落库）。
    private static RawPacket Frame(int offsetMs) =>
        new(
            PcapFixture.HttpGetFrame(),
            LinkType: 1,
            Timestamp: T0.AddMilliseconds(offsetMs),
            SourceKind: CaptureSourceKind.RawSocket);

    private static int CountOf(List<RawPacket> received)
    {
        lock (received)
        {
            return received.Count;
        }
    }

    private static RawPacket[] Peek(List<RawPacket> received)
    {
        lock (received)
        {
            return [.. received];
        }
    }

    // 轮询等待异步条件成立（热更新是并发行为，只能等到某个可观测状态出现）。
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition(), "等待热更新生效超时。");
    }

    private static async Task<long> WaitForOpenSessionAsync(ISessionStore store)
    {
        for (var i = 0; i < 200; i++)
        {
            var sessions = await store.ListSessionsAsync(CancellationToken.None);
            if (sessions.Count > 0)
            {
                return sessions[0].Id;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new InvalidOperationException("等待抓包会话创建超时。");
    }

    // 会话创建与多网卡登记之间有几毫秒窗口：未登记时重试，避免测试踩到启动竞态。
    private static async Task<Result<bool>> AddWhenRunningAsync(CaptureService capture, long sessionId, InterfaceSelector selector)
    {
        for (var i = 0; i < 200; i++)
        {
            var attempt = await capture.AddCaptureInterfaceAsync(sessionId, selector, TestContext.Current.CancellationToken);
            if (attempt.IsSuccess || attempt.Error?.Code != "capture.multi.not_running")
            {
                return attempt;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new InvalidOperationException("等待多网卡会话登记超时。");
    }

    // 按给定顺序交付的有限源：每个包后让出一次，让多源泵自然交错。
    private sealed class TimedSource : ICaptureSource
    {
        private readonly IReadOnlyList<RawPacket> _frames;

        public TimedSource(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public CaptureSourceKind Kind => CaptureSourceKind.RawSocket;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var frame in _frames)
            {
                await Task.Yield();
                yield return frame;
            }
        }
    }

    // 每次 Create 出一个新源，并按打开参数记录网卡：验证多网卡入口「一网卡一源」。
    private sealed class PerInterfaceFactory : ICaptureSourceFactory
    {
        private int _created;

        public List<string> OpenedInterfaces { get; } = [];

        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public bool Supports(CaptureOpenOptions options) => options.Interfaces is { Count: > 0 };

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public CaptureCapabilities ProbeCapabilities() => new(SupportsKernelFilter: true);

        public ICaptureSource Create()
        {
            var index = Interlocked.Increment(ref _created);
            return new RecordingSource(
                this,
                index == 1 ? [Frame(0), Frame(30)] : [Frame(10), Frame(20)]);
        }
    }

    private sealed class RecordingSource(PerInterfaceFactory owner, IReadOnlyList<RawPacket> frames) : ICaptureSource
    {
        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
        {
            lock (owner.OpenedInterfaces)
            {
                owner.OpenedInterfaces.Add(options.Interfaces![0].Id);
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var frame in frames)
            {
                await Task.Yield();
                yield return frame;
            }
        }
    }

    private sealed class CapturingLogSink : ILogSink
    {
        public List<LogEntry> Entries { get; } = [];

        public LogLevel MinLevel => LogLevel.Trace;

        public void Write(in LogEntry entry) => Entries.Add(entry);

        public void Flush()
        {
        }
    }

    // 实时源替身：交付给定帧后持续空闲，直到被取消——模拟「网卡一直在抓但暂时没有包」。
    private sealed class BlockingSource(params RawPacket[] frames) : ICaptureSource
    {
        public CaptureSourceKind Kind => CaptureSourceKind.RawSocket;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public bool Closed { get; private set; }

        public List<string>? Opened { get; init; }

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
        {
            if (Opened is not null)
            {
                lock (Opened)
                {
                    Opened.Add(options.Interfaces?[0].Id ?? string.Empty);
                }
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(CancellationToken ct)
        {
            Closed = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var frame in frames)
            {
                await Task.Yield();
                yield return frame;
            }

            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        }
    }

    // 每张网卡一个持续空闲源，并记录打开时收到的接口 ID。
    private sealed class BlockingInterfaceFactory : ICaptureSourceFactory
    {
        public List<string> Opened { get; } = [];

        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public bool Supports(CaptureOpenOptions options) => options.Interfaces is { Count: > 0 };

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public CaptureCapabilities ProbeCapabilities() => new(SupportsKernelFilter: true);

        public ICaptureSource Create() => new BlockingSource(Frame(0)) { Opened = Opened };
    }
}
