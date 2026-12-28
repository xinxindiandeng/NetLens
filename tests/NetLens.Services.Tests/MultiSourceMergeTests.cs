namespace NetLens.Services.Tests;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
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
            TimeSpan.FromMilliseconds(20),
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

    private sealed class CapturingLogSink : ILogSink
    {
        public List<LogEntry> Entries { get; } = [];

        public LogLevel MinLevel => LogLevel.Trace;

        public void Write(in LogEntry entry) => Entries.Add(entry);

        public void Flush()
        {
        }
    }
}
