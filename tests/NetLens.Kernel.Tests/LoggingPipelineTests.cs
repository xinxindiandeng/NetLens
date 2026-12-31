namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using Xunit;

public sealed class LoggingPipelineTests
{
    private static LogEntry Info(string message, string category = "cat", string eventId = "CAP-1001") =>
        new(DateTimeOffset.UnixEpoch, LogLevel.Info, category, eventId, message);

    [Fact]
    public void Redactor_MasksSensitiveKeyValues_Props_AndBareTokens()
    {
        var redactor = new LogRedactor();
        Assert.Contains("authorization", redactor.SensitiveKeys);
        Assert.Contains("cookie", redactor.SensitiveKeys);

        Assert.Equal("no sensitive value here", redactor.Redact("no sensitive value here"));
        Assert.Equal(string.Empty, redactor.Redact(string.Empty));

        var header = redactor.Redact("Authorization: Bearer abc.def.ghi next=1");
        Assert.DoesNotContain("abc.def.ghi", header, StringComparison.Ordinal);
        Assert.Contains("Authorization", header, StringComparison.Ordinal);
        Assert.Contains("***", header, StringComparison.Ordinal);

        var query = redactor.Redact("token=abc123&user=bob");
        Assert.DoesNotContain("abc123", query, StringComparison.Ordinal);
        Assert.Contains("token=***", query, StringComparison.Ordinal);
        Assert.Contains("user=bob", query, StringComparison.Ordinal);

        var json = redactor.Redact("{\"token\":\"s3cr3t\",\"user\":\"bob\"}");
        Assert.DoesNotContain("s3cr3t", json, StringComparison.Ordinal);
        Assert.Contains("\"user\":\"bob\"", json, StringComparison.Ordinal);

        var cookie = redactor.Redact("Cookie: sid=aaa; theme=dark");
        Assert.DoesNotContain("sid=aaa", cookie, StringComparison.Ordinal);
        Assert.DoesNotContain("theme=dark", cookie, StringComparison.Ordinal);

        var bare = redactor.Redact("call failed with Bearer eyJhbGciOi.abc.def");
        Assert.DoesNotContain("eyJhbGciOi", bare, StringComparison.Ordinal);
        Assert.Contains("Bearer ***", bare, StringComparison.Ordinal);

        Assert.Equal("***", redactor.RedactValue("token", "secret-value"));
        Assert.Equal("bob", redactor.RedactValue("user", "bob"));
        Assert.Null(redactor.RedactValue("token", null));

        var props = redactor.RedactProps(new Dictionary<string, object?>
        {
            ["password"] = "hunter2",
            ["user"] = "bob",
            ["note"] = "token=abc",
        });
        Assert.Equal("***", props["password"]);
        Assert.Equal("bob", props["user"]);
        Assert.Equal("token=***", props["note"]);

        var custom = new LogRedactor(["session_id"]);
        Assert.DoesNotContain("xyz", custom.Redact("session_id=xyz"), StringComparison.Ordinal);
    }

    [Fact]
    public void Sampler_LimitsPerCategoryPerSecond_AndNeverDropsWarnOrError()
    {
        var nowMs = 10_000L;
        var sampler = new LogSampler(maxPerCategoryPerSecond: 2, alwaysLogFirst: 1, clockMs: () => nowMs);

        // 首条无条件直通；其后每秒最多 2 条。
        Assert.True(sampler.ShouldWrite(Info("first")));
        Assert.True(sampler.ShouldWrite(Info("second")));
        Assert.True(sampler.ShouldWrite(Info("third")));
        Assert.False(sampler.ShouldWrite(Info("fourth")));
        Assert.Equal(1, sampler.SuppressedCount);

        // 其他 Category 独立计数；Warn / Error 始终放行。
        Assert.True(sampler.ShouldWrite(Info("other", category: "cat2")));
        Assert.True(sampler.ShouldWrite(Info("warn", eventId: "CAP-2001") with { Level = LogLevel.Warn }));
        Assert.True(sampler.ShouldWrite(Info("error", eventId: "CAP-3001") with { Level = LogLevel.Error }));
        Assert.Equal(2, sampler.TrackedCategoryCount);

        // 下一秒窗口重置。
        nowMs += 1000;
        Assert.True(sampler.ShouldWrite(Info("next-second")));
        Assert.True(sampler.ShouldWrite(Info("next-second-2")));
        Assert.False(sampler.ShouldWrite(Info("next-second-3")));
    }

    [Fact]
    public void ErrorAggregator_AggregatesSameExceptionInWindow_AndReleasesAfterwards()
    {
        var now = new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);
        var aggregator = new ErrorAggregator(windowSeconds: 10, maxDistinct: 16, nowUtc: () => now);
        var boom = new InvalidOperationException("boom");
        var entry = Info("failed") with { Level = LogLevel.Error, EventId = "CAP-3001", Exception = boom };

        var first = aggregator.Track(in entry, out var suppressedFirst);
        Assert.NotNull(first);
        Assert.Equal(0, suppressedFirst);

        var dup1 = aggregator.Track(in entry, out var suppressed1);
        Assert.Null(dup1);
        Assert.Equal(1, suppressed1);

        var dup2 = aggregator.Track(in entry, out var suppressed2);
        Assert.Null(dup2);
        Assert.Equal(2, suppressed2);

        // 无异常条目与不同异常指纹不受影响。
        var plain = Info("plain") with { Level = LogLevel.Error };
        Assert.NotNull(aggregator.Track(in plain, out var plainSuppressed));
        Assert.Equal(0, plainSuppressed);
        var other = entry with { Exception = new InvalidOperationException("other") };
        Assert.NotNull(aggregator.Track(in other, out _));

        // 窗口过期后重新放行。
        now = now.AddSeconds(11);
        Assert.NotNull(aggregator.Track(in entry, out var afterWindow));
        Assert.Equal(0, afterWindow);
        Assert.Equal(1, aggregator.TrackedCount);
    }

    [Fact]
    public void Pipeline_FiltersRedactsAggregatesFansOutAndNotifiesLiveSubscribers()
    {
        var ok = new RecordingSink();
        var errorsOnly = new RecordingSink(LogLevel.Error);
        var throwing = new ThrowingSink();
        using var pipeline = new LogPipeline(
            new LogPipelineOptions(MinLevel: LogLevel.Info, Async: false, MaxEventsPerCategoryPerSecond: 2, DroppedSelfLogIntervalSeconds: 0),
            [ok, errorsOnly, throwing]);

        // 低于管道级别直接丢弃；高于落点级别被落点过滤。
        pipeline.Write(Info("debug") with { Level = LogLevel.Debug });
        pipeline.Write(Info("hello token=abc123") with { EventId = "CAP-1001" });
        var written = ok.Snapshot();
        Assert.Single(written);
        Assert.Contains("token=***", written[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", written[0].Message, StringComparison.Ordinal);
        Assert.Empty(errorsOnly.Snapshot());
        Assert.Equal(1, pipeline.SinkFaultCount);

        // 同异常只放行首条（后续被聚合），第二个仅在 Error 阈值落点收到首条。
        var failed = Info("boom happened", category: "err") with
        {
            Level = LogLevel.Error,
            EventId = "CAP-3001",
            Exception = new InvalidOperationException("boom"),
        };
        pipeline.Write(failed);
        pipeline.Write(failed);
        pipeline.Write(failed);
        Assert.Equal(2, pipeline.AggregatedCount);
        Assert.Single(errorsOnly.Snapshot());

        // 实时订阅收到的是脱敏后的条目，退订后不再收到。
        var live = new List<LogEntry>();
        var subscription = pipeline.SubscribeLive(entry => live.Add(entry));
        pipeline.Write(Info("live token=xyz", category: "live") with { EventId = "CAP-1002" });
        subscription.Dispose();
        pipeline.Write(Info("after dispose", category: "live") with { EventId = "CAP-1002" });
        Assert.Single(live);
        Assert.Contains("token=***", live[0].Message, StringComparison.Ordinal);

        // 采样：同一 Category 超过每秒 2 条的部分被计数抑制（前 20 条直通，故写 25 条）。
        for (var i = 0; i < 25; i++)
        {
            pipeline.Write(Info($"burst {i}", category: "burst"));
        }

        Assert.True(pipeline.SampledOutCount > 0);
    }

    [Fact]
    public void Pipeline_AsyncMode_FlushDrainsToSinks_AndDisposeStopsWrites()
    {
        var sink = new RecordingSink();
        var pipeline = new LogPipeline(
            new LogPipelineOptions(MinLevel: LogLevel.Info, Async: true, ChannelCapacity: 64, DroppedSelfLogIntervalSeconds: 0),
            [sink]);
        for (var i = 0; i < 5; i++)
        {
            pipeline.Write(Info($"async {i}", category: "async"));
        }

        pipeline.Flush();
        Assert.Equal(5, sink.Snapshot().Count);
        Assert.Equal(0, pipeline.DroppedCount);

        pipeline.Dispose();
        pipeline.Write(Info("after dispose", category: "async"));
        pipeline.Flush();
        Assert.Equal(5, sink.Snapshot().Count);
    }

    [Fact]
    public void Pipeline_EmitsSelfWarn_WhenQueueOverflows()
    {
        var gate = new ManualResetEventSlim(false);
        var started = new ManualResetEventSlim(false);
        var sink = new BlockingSink(gate, started);
        var recording = new RecordingSink();
        using var pipeline = new LogPipeline(
            new LogPipelineOptions(MinLevel: LogLevel.Info, Async: true, ChannelCapacity: 1, DroppedSelfLogIntervalSeconds: 10),
            [sink, recording]);
        // 第一条进入后台处理并阻塞，第二条填满队列，后续触发丢弃与自记 Warn（DIA-2002）。
        pipeline.Write(Info("blocked", category: "overflow"));
        Assert.True(started.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        for (var i = 0; i < 5; i++)
        {
            pipeline.Write(Info($"drop {i}", category: "overflow"));
        }

        Assert.True(pipeline.DroppedCount >= 1);
        Assert.Contains(recording.Snapshot(), entry => entry.EventId == LogEvents.LogFanoutDropped);
        gate.Set();
        pipeline.Flush();
        Assert.Equal(3, sink.Writes);
    }

    [Fact]
    public void FileLogSink_WritesFlushesRotates_AndKeepsMaxFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "netlens-filelog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var sink = new FileLogSink(dir, "netlens", maxFileBytes: 200, maxFiles: 3, minLevel: LogLevel.Info);
            sink.Write(Info("below level") with { Level = LogLevel.Debug });
            for (var i = 0; i < 12; i++)
            {
                sink.Write(Info($"message-{i:D2}-" + new string('x', 40)));
            }

            sink.Flush();
            var files = Directory.GetFiles(dir, "netlens*.log");
            Assert.InRange(files.Length, 2, 3);
            Assert.Equal(0, sink.DroppedCount);
            sink.Dispose();
            sink.Dispose();
            sink.Write(Info("after dispose"));
            sink.Flush();

            var active = Path.Combine(dir, "netlens.log");
            Assert.True(File.Exists(active));
            var content = File.ReadAllText(active);
            Assert.Contains("message-11-", content, StringComparison.Ordinal);
            Assert.DoesNotContain("below level", content, StringComparison.Ordinal);
            Assert.All(Directory.GetFiles(dir, "netlens*.log"), path => Assert.True(new FileInfo(path).Length > 0));
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void FileLogSink_FlushesWhenQueueDrains_WithoutExplicitFlush()
    {
        // 回归：低流量阶段（会话刚停止、不再有新日志）队列排空即刷盘，否则日志尾部会滞留在 StreamWriter / FileStream
        // 缓冲里，文件出现缺行甚至半行；这里写入 1 条后不调用 Flush()，只等后台泵排空即应可读到完整一行。
        var dir = Path.Combine(Path.GetTempPath(), "netlens-filelog-drain-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var sink = new FileLogSink(dir, "netlens", maxFileBytes: 4096, maxFiles: 3, minLevel: LogLevel.Info);
            sink.Write(Info("drain-flush-marker"));
            var active = Path.Combine(dir, "netlens.log");
            var deadline = Environment.TickCount64 + 3000;
            var content = string.Empty;
            while (Environment.TickCount64 < deadline)
            {
                if (File.Exists(active))
                {
                    using var stream = new FileStream(active, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(stream);
                    content = reader.ReadToEnd();
                    if (content.Contains("drain-flush-marker", StringComparison.Ordinal) && content.EndsWith('\n'))
                    {
                        break;
                    }
                }

                Thread.Sleep(20);
            }

            Assert.Contains("drain-flush-marker", content, StringComparison.Ordinal);
            Assert.EndsWith("\n", content, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void Pipeline_Dispose_ReleasesWrappedFileSinkHandle()
    {
        // 回归：CompositeLogSink 未实现 IDisposable 时，LogPipeline.Dispose 不会关闭它包裹的 FileLogSink，
        // 日志文件句柄滞留到 GC，进程内删除日志目录会偶发 IOException。
        var dir = Path.Combine(Path.GetTempPath(), "netlens-filelog-dispose-" + Guid.NewGuid().ToString("N"));
        var fileSink = new FileLogSink(dir, "netlens");
        var pipeline = new LogPipeline(
            new LogPipelineOptions(MinLevel: LogLevel.Info, Async: false, DroppedSelfLogIntervalSeconds: 0),
            [new CompositeLogSink([new RecordingSink(), fileSink])]);
        pipeline.Write(Info("handle-marker"));
        pipeline.Flush();
        Assert.True(File.Exists(Path.Combine(dir, "netlens.log")));

        pipeline.Dispose();

        // 句柄已释放：可独占打开并删除整个目录。
        using (new FileStream(Path.Combine(dir, "netlens.log"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void ModuleLogContext_FormatsAttachesScopeAndException_AndRespectsMinLevel()
    {
        var sink = new RecordingSink();
        var context = new ModuleLogContext(sink, "M01", "NetLens.Modules.Capture.Test");
        context.Info("CAP-1001", "打开 {0} 个端口，耗时 {1}ms", 3, 12);
        var first = Assert.Single(sink.Snapshot());
        Assert.Equal("打开 3 个端口，耗时 12ms", first.Message);
        Assert.Equal("M01", first.ModuleId);
        Assert.Equal("NetLens.Modules.Capture.Test", first.Category);
        Assert.Null(first.SessionId);
        Assert.Equal(Guid.Empty, first.TraceId);

        var trace = Guid.NewGuid();
        using (context.Scope(sessionId: 7, flowId: 9, traceId: trace))
        {
            context.Warn("CAP-2001", "背压 {0}", 2);
        }

        context.Debug("CAP-1002", "scope ended");
        var entries = sink.Snapshot();
        Assert.Equal(3, entries.Count);
        Assert.Equal(7, entries[1].SessionId);
        Assert.Equal(9, entries[1].FlowId);
        Assert.Equal(trace, entries[1].TraceId);
        Assert.Equal("M01", entries[1].ModuleId);
        Assert.Equal(LogLevel.Warn, entries[1].Level);
        Assert.Null(entries[2].SessionId);
        Assert.Equal(Guid.Empty, entries[2].TraceId);

        var error = new InvalidOperationException("boom");
        context.Error("CAP-3001", "failed {0}", error, "x");
        var last = sink.Snapshot()[^1];
        Assert.Equal(LogLevel.Error, last.Level);
        Assert.Same(error, last.Exception);
        Assert.Equal("failed x", last.Message);

        var quiet = new ModuleLogContext(new RecordingSink(LogLevel.Warn), "M01", "quiet");
        Assert.False(quiet.IsEnabled(LogLevel.Info));
        Assert.True(quiet.IsEnabled(LogLevel.Warn));
    }

    [Fact]
    public void LogEventRegistry_ContainsLogFanoutDroppedCode()
    {
        Assert.True(LogEventIdRegistry.TryGet(LogEvents.LogFanoutDropped, out var descriptor));
        Assert.Equal("DIA", descriptor!.Prefix);
        Assert.Equal(LogLevel.Warn, descriptor.Level);
    }

    private sealed class RecordingSink : ILogSink
    {
        private readonly object _gate = new();
        private readonly List<LogEntry> _entries = [];

        public RecordingSink(LogLevel minLevel = LogLevel.Trace) => MinLevel = minLevel;

        public LogLevel MinLevel { get; }

        public void Write(in LogEntry entry)
        {
            lock (_gate)
            {
                _entries.Add(entry);
            }
        }

        public void Flush()
        {
        }

        public IReadOnlyList<LogEntry> Snapshot()
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    private sealed class ThrowingSink : ILogSink
    {
        public LogLevel MinLevel => LogLevel.Trace;

        public void Write(in LogEntry entry) => throw new InvalidOperationException("sink failure");

        public void Flush() => throw new InvalidOperationException("sink failure");
    }

    private sealed class BlockingSink : ILogSink
    {
        private readonly ManualResetEventSlim _gate;
        private readonly ManualResetEventSlim _started;
        private int _writes;
        private int _blockedOnce;

        public BlockingSink(ManualResetEventSlim gate, ManualResetEventSlim started)
        {
            _gate = gate;
            _started = started;
        }

        public LogLevel MinLevel => LogLevel.Trace;

        public int Writes => Volatile.Read(ref _writes);

        public void Write(in LogEntry entry)
        {
            Interlocked.Increment(ref _writes);
            if (Interlocked.Exchange(ref _blockedOnce, 1) != 0)
            {
                return;
            }

            _started.Set();
            _gate.Wait(TimeSpan.FromSeconds(5));
        }

        public void Flush()
        {
        }
    }
}
