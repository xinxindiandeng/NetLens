namespace NetLens.TShark.Tests;

using System.Buffers.Binary;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Modules.Dissection;
using NetLens.Modules.TShark;
using Xunit;

/// <summary>TShark 兜底解析器单测：管线接线、结果投影、缓存 LRU、失败隔离与熔断。</summary>
public sealed class TSharkFallbackDissectorTests
{
    private const string MqttOutput = """
        {"index":{"_index":"packets-1"}}
        {"layers":{"frame":{"frame_frame_len":["60"]},"eth":{"eth_eth_type":"0x0800"},"ip":{"ip_ip_src":"10.0.0.1"},"tcp":{"tcp_tcp_dstport":"1883"},"mqtt":{"mqtt_mqtt_topic":"sensors/temp","mqtt_mqtt_contype":"3"}}}
        """;

    [Fact]
    public void Pipeline_UnknownTcpPayload_UsesFallbackAndAttachesNewLayerUnderTcp()
    {
        var runner = new ScriptedRunner((_, _, _) => Success(MqttOutput));
        var log = new RecordingLogSink();
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", runner, log);
        var pipeline = DissectorPipelineFactory.Create(log, fallback);
        var frame = TcpFrame(1883, Encoding.ASCII.GetBytes("mqtt-connect"));
        var payloadLength = frame.Length - 14 - 20 - 20;

        var result = Run(pipeline, frame);

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        Assert.Equal("eth", result.Root.FilterName);
        var tcp = result.Root.Find("tcp");
        Assert.NotNull(tcp);
        var mqtt = Assert.Single(tcp!.Children);
        Assert.Equal("mqtt", mqtt.FilterName);
        Assert.Equal(ProtocolId.Custom, mqtt.Id);
        Assert.Equal("sensors/temp", mqtt.Field("mqtt_mqtt_topic")!.DisplayValue);
        Assert.Equal(tcp.Offset + 20, mqtt.Offset);
        Assert.Equal(payloadLength, mqtt.Length);
        Assert.Empty(mqtt.Children);
        Assert.Equal(ProtocolId.Tcp, result.FlowKey!.Value.Transport);
        Assert.Equal(1, runner.CallCount);
        Assert.Empty(log.Entries);

        // 参数以数组传递且临时 pcap 文件在解析后被删除（无残留文件）。
        Assert.Equal(5, runner.LastArguments!.Count);
        Assert.Equal("-n", runner.LastArguments[0]);
        Assert.Equal("-r", runner.LastArguments[1]);
        Assert.Equal("-T", runner.LastArguments[3]);
        Assert.Equal("ek", runner.LastArguments[4]);
        var pcapPath = runner.LastPcapPath!;
        Assert.EndsWith(".pcap", pcapPath, StringComparison.Ordinal);
        Assert.False(File.Exists(pcapPath));
        Assert.NotNull(runner.LastPcapBytes);
        Assert.Equal(40 + frame.Length, runner.LastPcapBytes!.Length);
        Assert.Equal(0xD4, runner.LastPcapBytes[0]);
        Assert.Equal(0xC3, runner.LastPcapBytes[1]);
        Assert.Equal(0xB2, runner.LastPcapBytes[2]);
        Assert.Equal(0xA1, runner.LastPcapBytes[3]);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(runner.LastPcapBytes.AsSpan(20)));
        Assert.Equal((uint)frame.Length, BinaryPrimitives.ReadUInt32LittleEndian(runner.LastPcapBytes.AsSpan(32)));
    }

    [Fact]
    public void Pipeline_FallbackFailure_KeepsBuiltInTreeAndLogs()
    {
        var runner = new ScriptedRunner((_, _, _) => new TSharkRunResult(true, 0, "WARNING: no json", string.Empty, false));
        var log = new RecordingLogSink();
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", runner, log);
        var pipeline = DissectorPipelineFactory.Create(log, fallback);

        var result = Run(pipeline, TcpFrame(1883, [1, 2, 3]));

        // 解析失败只回退为内置结果（eth/ip/tcp），不会抛出也不产生未知兜底节点。
        Assert.Equal("eth", result.Root.FilterName);
        Assert.NotNull(result.Root.Find("tcp"));
        Assert.Null(result.Root.Find("mqtt"));
        Assert.Null(result.Root.Find("data"));
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogEvents.TSharkEkParseFailed, entry.EventId);
        Assert.Equal(LogLevel.Warn, entry.Level);
        Assert.Contains("EK JSON", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pipeline_ProcessFailure_LogsProcessEventAndFallsBack()
    {
        var runner = new ScriptedRunner((_, _, _) => new TSharkRunResult(false, -1, string.Empty, string.Empty, false, "找不到可执行文件"));
        var log = new RecordingLogSink();
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", runner, log);
        var pipeline = DissectorPipelineFactory.Create(log, fallback);

        var result = Run(pipeline, TcpFrame(1883, [1, 2, 3]));

        Assert.NotNull(result.Root.Find("tcp"));
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogEvents.TSharkProcessFailed, entry.EventId);
        Assert.Contains("找不到可执行文件", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pipeline_SuccessButNoNewLayer_ReturnsOriginalTreeWithoutFailure()
    {
        const string onlyKnown = """
            {"layers":{"frame":{},"eth":{},"ip":{},"tcp":{},"data":{"data_data":"00"}}}
            """;
        var runner = new ScriptedRunner((_, _, _) => Success(onlyKnown));
        var log = new RecordingLogSink();
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", runner, log);
        var pipeline = DissectorPipelineFactory.Create(log, fallback);

        var result = Run(pipeline, TcpFrame(1883, [1, 2, 3]));

        Assert.NotNull(result.Root.Find("tcp"));
        Assert.Null(result.Root.Find("data"));
        Assert.Empty(log.Entries);
        Assert.Equal(0, fallback.ConsecutiveFailures);
    }

    [Fact]
    public void Cache_ReturnsCachedNodeForSameFrame_AndEvictsLeastRecentlyUsed()
    {
        var runner = new ScriptedRunner((_, _, _) => Success(MqttOutput));
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", runner, cacheSize: 2);
        var pipeline = DissectorPipelineFactory.Create(fallback: fallback);
        var frameA = TcpFrame(1883, [1]);
        var frameB = TcpFrame(1884, [2]);
        var frameC = TcpFrame(1885, [3]);

        Run(pipeline, frameA);
        Run(pipeline, frameA);
        Assert.Equal(1, runner.CallCount);
        Assert.Equal(1, fallback.CacheCount);

        Run(pipeline, frameB);
        Assert.Equal(2, runner.CallCount);
        // 再访问 A → A 变为最近使用，B 成为最久未用；插入 C 时淘汰 B。
        Run(pipeline, frameA);
        Assert.Equal(2, runner.CallCount);
        Run(pipeline, frameC);
        Assert.Equal(3, runner.CallCount);
        Assert.Equal(2, fallback.CacheCount);
        Run(pipeline, frameB);
        Assert.Equal(4, runner.CallCount);
        Assert.Equal(2, fallback.CacheCount);
    }

    [Fact]
    public void CircuitBreaker_OpensAfterThreshold_AndHalfOpensAfterCooldown()
    {
        var now = 1_000L;
        var fail = true;
        var runner = new ScriptedRunner((_, _, _) => fail
            ? new TSharkRunResult(true, 2, string.Empty, "boom", false)
            : Success(MqttOutput));
        var log = new RecordingLogSink();
        using var fallback = new TSharkFallbackDissector(
            "C://fake//tshark.exe",
            runner,
            log,
            failureThreshold: 2,
            circuitOpenMs: 60_000,
            clock: () => now);
        var pipeline = DissectorPipelineFactory.Create(log, fallback);
        var frame = TcpFrame(1883, [1]);
        var first = Run(pipeline, frame);
        var second = Run(pipeline, frame);
        Assert.NotNull(first.Root.Find("tcp"));
        Assert.NotNull(second.Root.Find("tcp"));
        Assert.Equal(2, runner.CallCount);
        Assert.Equal(2, fallback.ConsecutiveFailures);
        Assert.Equal(2, log.Entries.Count(entry => entry.EventId == LogEvents.TSharkProcessFailed));
        Assert.Contains("熔断", log.Entries[^1].Message, StringComparison.Ordinal);

        // 熔断期内不再起进程。
        Run(pipeline, frame);
        Assert.Equal(2, runner.CallCount);
        // 冷却结束自动半开重试并恢复。
        now += 60_001;
        Assert.True(fallback.CanDissect(ContextFor(pipeline, frame)));
        fail = false;
        var recovered = Run(pipeline, frame);
        Assert.Equal("mqtt", Assert.Single(recovered.Root.Find("tcp")!.Children).FilterName);
        Assert.Equal(3, runner.CallCount);
        Assert.Equal(0, fallback.ConsecutiveFailures);
    }

    [Fact]
    public void Timeout_IsReportedAsProcessFailure()
    {
        var runner = new ScriptedRunner((_, _, _) => new TSharkRunResult(true, -1, string.Empty, string.Empty, true, "超过 5 秒未退出。"));
        var log = new RecordingLogSink();
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", runner, log);
        var pipeline = DissectorPipelineFactory.Create(log, fallback);

        var result = Run(pipeline, TcpFrame(1883, [1]));

        Assert.NotNull(result.Root.Find("tcp"));
        Assert.Contains("超时", Assert.Single(log.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RootUnknownWithFallback_AttachesFullTsharkChainAsRoot()
    {
        const string full = """
            {"layers":{"frame":{},"eth":{},"ip":{},"tcp":{},"mqtt":{"mqtt_mqtt_topic":"x"}}}
            """;
        var runner = new ScriptedRunner((_, _, _) => Success(full));
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", runner);
        var pipeline = DissectorPipelineFactory.Create(fallback: fallback);
        // 未识别链路类型（DLT=147）→ 根协议 Unknown，兜底按整帧接管。
        var frame = TcpFrame(1883, [1]);
        var pool = new PacketBufferPool();
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: 147, Timestamp: DateTimeOffset.UnixEpoch, SourceKind: CaptureSourceKind.File);
        using var buffer = pool.Rent(frame, meta);

        var result = pipeline.Run(buffer, 1);

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        Assert.Equal("eth", result.Root.FilterName);
        Assert.Equal("mqtt", result.Root.Find("mqtt")!.FilterName);
        Assert.Equal(1, runner.CallCount);
    }

    [Fact]
    public void CacheWarmer_DisposeIsIdempotent()
    {
        using var fallback = new TSharkFallbackDissector("C://fake//tshark.exe", new ScriptedRunner((_, _, _) => Success(MqttOutput)));
        fallback.Dispose();
        fallback.Dispose();
        Assert.Equal("tshark", fallback.Metadata.FilterName);
        Assert.Equal(1000, fallback.Metadata.Priority);
    }

    private static DissectionContext ContextFor(DissectorPipeline pipeline, byte[] frame)
    {
        var pool = new PacketBufferPool();
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: 1, Timestamp: DateTimeOffset.UnixEpoch, SourceKind: CaptureSourceKind.File);
        var buffer = pool.Rent(frame, meta);
        var context = new DissectionContext(buffer.Memory, 0, frame.Length, null, new DissectionOptions(EnableTSharkFallback: true), linkType: 1);
        buffer.Dispose();
        return context;
    }

    private static DissectedPacket Run(DissectorPipeline pipeline, byte[] frame)
    {
        var pool = new PacketBufferPool();
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: 1, Timestamp: DateTimeOffset.UnixEpoch, SourceKind: CaptureSourceKind.File);
        using var buffer = pool.Rent(frame, meta);
        return pipeline.Run(buffer, 1);
    }

    private static TSharkRunResult Success(string output) => new(true, 0, output, string.Empty, false);

    private static byte[] TcpFrame(ushort dstPort, byte[] payload)
    {
        var tcp = new byte[20 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(tcp, 41000);
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt32BigEndian(tcp.AsSpan(4), 1000);
        tcp[12] = 0x50;
        tcp[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(14), 65535);
        payload.CopyTo(tcp, 20);
        var ip = new byte[20 + tcp.Length];
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip.AsSpan(2), (ushort)ip.Length);
        ip[8] = 64;
        ip[9] = 6;
        new byte[] { 10, 0, 0, 1 }.CopyTo(ip, 12);
        new byte[] { 10, 0, 0, 2 }.CopyTo(ip, 16);
        tcp.CopyTo(ip, 20);
        var frame = new byte[14 + ip.Length];
        new byte[] { 0x02, 0, 0, 0, 0, 2 }.CopyTo(frame, 0);
        new byte[] { 0x02, 0, 0, 0, 0, 1 }.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), 0x0800);
        ip.CopyTo(frame, 14);
        return frame;
    }

    private sealed class ScriptedRunner : ITSharkProcessRunner
    {
        private readonly Func<string, IReadOnlyList<string>, TimeSpan, TSharkRunResult> _handler;

        public ScriptedRunner(Func<string, IReadOnlyList<string>, TimeSpan, TSharkRunResult> handler) => _handler = handler;

        public int CallCount { get; private set; }

        public IReadOnlyList<string>? LastArguments { get; private set; }

        public string? LastPcapPath { get; private set; }

        public byte[]? LastPcapBytes { get; private set; }

        public TSharkRunResult Run(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout)
        {
            CallCount++;
            LastArguments = arguments;
            var pcapPath = arguments.Count > 2 ? arguments[2] : string.Empty;
            LastPcapPath = pcapPath;
            LastPcapBytes = File.Exists(pcapPath) ? File.ReadAllBytes(pcapPath) : null;
            return _handler(executablePath, arguments, timeout);
        }
    }

    private sealed class RecordingLogSink : ILogSink
    {
        private readonly List<LogEntry> _entries = [];

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public LogLevel MinLevel => LogLevel.Debug;

        public void Write(in LogEntry entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        public void Flush()
        {
        }
    }
}
