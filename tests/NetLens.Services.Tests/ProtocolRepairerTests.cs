namespace NetLens.Services.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// 协议修复器链（主文档 §13.4.2 / §13.4.3）：HTTP/1 分帧（Content-Length / chunked / 冲突 TE / 不可带 body 方法）、
/// HTTP/2 与 TLS 原始平面变长拒绝与定长放行、TCP/UDP/IPv4/IPv6 长度与校验和修复、分片拒绝、
/// TCP 序号补偿表与 fail-closed、注册表顺序与异常隔离。
/// </summary>
public sealed class ProtocolRepairerTests
{
    private const int TcpPayloadOffset = 54;
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] SrcIp = [192, 0, 2, 10];
    private static readonly byte[] DstIp = [198, 51, 100, 7];
    private static readonly byte[] SrcIp6 = [0x20, 0x01, 0x0D, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1];
    private static readonly byte[] DstIp6 = [0x20, 0x01, 0x0D, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2];

    [Fact]
    public void Engine_RewritesContentLength_AndFixesTransportLengthsAndChecksums()
    {
        const string Head = "POST /api HTTP/1.1\r\nHost: example.com\r\nContent-Length: 2\r\n\r\n";
        var payload = Encoding.ASCII.GetBytes(Head + "hi");
        var frame = EthIpv4Tcp(payload);
        var bodyOffset = TcpPayloadOffset + Head.Length;
        var plan = Plan([new MutationOp(MutationKind.Replace, bodyOffset, DeleteLength: 2, Data: Encoding.ASCII.GetBytes("hello"))]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.True(validation.IsValid, validation.FailureCode);
        var preview = validation.Preview!;
        Assert.Equal(3, preview.LengthDelta);
        Assert.Contains("Http1Repairer", preview.AppliedRepairers);
        Assert.Contains("TcpRepairer", preview.AppliedRepairers);
        Assert.Contains("Ipv4Repairer", preview.AppliedRepairers);
        Assert.Empty(preview.Issues);

        var result = preview.FramedBytes!.Value.ToArray();
        var text = Encoding.Latin1.GetString(result[TcpPayloadOffset..]);
        Assert.Contains("Content-Length: 5\r\n\r\nhello", text, StringComparison.Ordinal);
        Assert.Equal(result.Length - 14, BinaryPrimitives.ReadUInt16BigEndian(result.AsSpan(16, 2)));
        Assert.True(Ipv4ChecksumValid(result));
        Assert.True(TcpChecksumValidV4(result));
    }

    [Fact]
    public void Http1_Chunked_RepairsStaleChunkSize()
    {
        const string Head = "POST /api HTTP/1.1\r\nHost: example.com\r\nTransfer-Encoding: chunked\r\n\r\n";
        var payload = Encoding.ASCII.GetBytes(Head + "2\r\nhi\r\n0\r\n\r\n");
        var frame = EthIpv4Tcp(payload);
        var bodyOffset = TcpPayloadOffset + Head.Length + 3;
        var plan = Plan([new MutationOp(MutationKind.Replace, bodyOffset, DeleteLength: 2, Data: Encoding.ASCII.GetBytes("hello"))]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.Contains("Http1Repairer", validation.Preview!.AppliedRepairers);
        var result = validation.Preview.FramedBytes!.Value.ToArray();
        var text = Encoding.Latin1.GetString(result[TcpPayloadOffset..]);
        Assert.True(text.EndsWith("5\r\nhello\r\n0\r\n\r\n", StringComparison.Ordinal), text);
        Assert.True(TcpChecksumValidV4(result));
        Assert.True(Ipv4ChecksumValid(result));
    }

    [Fact]
    public void Http1_RemovesConflictingTransferEncoding()
    {
        const string Head = "POST /api HTTP/1.1\r\nHost: x\r\nContent-Length: 2\r\nTransfer-Encoding: chunked\r\n\r\n";
        var payload = Encoding.ASCII.GetBytes(Head + "hi");
        var frame = EthIpv4Tcp(payload);
        var plan = Plan([new MutationOp(MutationKind.PatchBytes, TcpPayloadOffset + Head.Length, Data: Encoding.ASCII.GetBytes("HI"))]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.Contains("Http1Repairer", validation.Preview!.AppliedRepairers);
        var text = Encoding.Latin1.GetString(validation.Preview.FramedBytes!.Value.Span[TcpPayloadOffset..]);
        Assert.DoesNotContain("Transfer-Encoding", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Content-Length: 2\r\n\r\nHI", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Http1_BodylessMethodWithContentLength_IsRejected()
    {
        const string Head = "GET / HTTP/1.1\r\nHost: x\r\nContent-Length: 5\r\n\r\n";
        var payload = Encoding.ASCII.GetBytes(Head);
        var frame = EthIpv4Tcp(payload);
        var plan = Plan([new MutationOp(MutationKind.PatchBytes, TcpPayloadOffset + 9, Data: "X"u8.ToArray())]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.HTTP_FRAMING_INVALID", validation.FailureCode);
        Assert.Contains(validation.Issues, issue => issue.RepairerId == "Http1Repairer" && issue.Severity == ModificationIssueSeverity.Error);
    }

    [Fact]
    public void Http2_RawPlaneLengthChange_IsBlocked()
    {
        var frame = EthIpv4Tcp(Http2PrefaceWithSettings());
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x00])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.H2_RAW_UNSUPPORTED", validation.FailureCode);
        var issue = Assert.Single(validation.Issues, item => item.Code == "MOD.H2_RAW_UNSUPPORTED");
        Assert.Equal(ModificationIssueSeverity.Blocker, issue.Severity);
        Assert.Equal("Http2Repairer", issue.RepairerId);
        Assert.False(string.IsNullOrEmpty(issue.Hint));
    }

    [Fact]
    public void Http2_FixedLengthReplacement_IsAllowed()
    {
        var payload = Http2PrefaceWithSettings();
        var frame = EthIpv4Tcp(payload);
        var plan = Plan([new MutationOp(MutationKind.PatchBytes, TcpPayloadOffset + payload.Length - 1, Data: [0x65])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.DoesNotContain("Http2Repairer", validation.Preview!.AppliedRepairers);
        Assert.Contains("TcpRepairer", validation.Preview.AppliedRepairers);
        Assert.True(TcpChecksumValidV4(validation.Preview.FramedBytes!.Value.ToArray()));
    }

    [Fact]
    public void Tls_RawPlaneLengthChange_IsBlocked()
    {
        byte[] record = [0x17, 0x03, 0x03, 0x00, 0x04, 0xAA, 0xBB, 0xCC, 0xDD];
        var frame = EthIpv4Tcp(record);
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x01, 0x02])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.TLS_ENCRYPTED_RESIZE", validation.FailureCode);
        var issue = Assert.Single(validation.Issues, item => item.Code == "MOD.TLS_ENCRYPTED_RESIZE");
        Assert.Equal(ModificationIssueSeverity.Blocker, issue.Severity);
        Assert.Equal("TlsRecordRepairer", issue.RepairerId);
    }

    [Fact]
    public void Tls_AppPlaneResize_ReframesAndSplitsRecords()
    {
        var repairer = new TlsRecordRepairer(maxRecordBytes: 8);
        byte[] originalPayload = [0x17, 0x03, 0x03, 0x00, 0x04, 0x01, 0x02, 0x03, 0x04];
        var body = Enumerable.Range(1, 15).Select(i => (byte)i).ToArray();
        byte[] modifiedPayload = [0x17, 0x03, 0x03, 0x00, 0x0F, .. body];
        var original = EthIpv4Tcp(originalPayload);
        var modified = EthIpv4Tcp(modifiedPayload);
        var options = new RepairOptions(AllowTlsRecordResize: true);
        var context = new RepairContext(
            original,
            modified.AsSpan(),
            [],
            options,
            ProtocolId.Tls,
            Flow(),
            PacketDirection.Outbound,
            Now);

        var result = repairer.Repair(in context);

        Assert.Empty(result.Issues);
        string[] expectedApplied = ["TlsRecordRepairer"];
        Assert.Equal(expectedApplied, result.Applied);
        var payload = result.Frame.AsSpan(TcpPayloadOffset).ToArray();
        Assert.Equal(5 + 8 + 5 + 7, payload.Length);
        Assert.Equal(8, BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(3, 2)));
        Assert.Equal(7, BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(16, 2)));
        Assert.Equal(0x17, payload[0]);
        Assert.Equal(0x17, payload[13]);
        Assert.Equal(body, payload[5..13].Concat(payload[18..]).ToArray());
    }

    [Fact]
    public void Ipv4_FragmentedVariableLength_IsBlocked()
    {
        var frame = EthIpv4Tcp(Encoding.ASCII.GetBytes("abcd"), fragment: true);
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x01])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.IP_FRAGMENT_UNREPAIRABLE", validation.FailureCode);
        Assert.Contains(validation.Issues, issue => issue.RepairerId == "Ipv4Repairer");
    }

    [Fact]
    public void Ipv6_UpdatesPayloadLength_AndRecomputesTcpChecksum()
    {
        var payload = Encoding.ASCII.GetBytes("abcdef");
        var frame = EthIpv6Tcp(payload);
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x01, 0x02, 0x03])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame, FlowV6()));

        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.Contains("TcpRepairer", validation.Preview!.AppliedRepairers);
        Assert.Contains("Ipv6Repairer", validation.Preview.AppliedRepairers);
        var result = validation.Preview.FramedBytes!.Value.ToArray();
        Assert.Equal(result.Length - 14 - 40, BinaryPrimitives.ReadUInt16BigEndian(result.AsSpan(14 + 4, 2)));
        Assert.True(TcpChecksumValidV6(result));
        Assert.Equal(0x60, result[14]);
    }

    [Fact]
    public void Ipv6_FragmentExtension_VariableLength_IsBlocked()
    {
        var frame = EthIpv6Tcp(Encoding.ASCII.GetBytes("abcd"), fragmentExtension: true);
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x01])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame, FlowV6()));

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.IP_FRAGMENT_UNREPAIRABLE", validation.FailureCode);
        Assert.Contains(validation.Issues, issue => issue.RepairerId == "Ipv6Repairer");
    }

    [Fact]
    public void Udp_UpdatesLengthAndChecksum_AndKeepsZeroChecksum()
    {
        var frame = EthIpv4Udp([0x11, 0x22, 0x33, 0x44]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(
            Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x55, 0x66])]),
            View(frame));

        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.Contains("UdpRepairer", validation.Preview!.AppliedRepairers);
        var result = validation.Preview.FramedBytes!.Value.ToArray();
        Assert.Equal(result.Length - 34, BinaryPrimitives.ReadUInt16BigEndian(result.AsSpan(34 + 4, 2)));
        Assert.True(UdpChecksumValidV4(result));

        var zero = EthIpv4Udp([0x11, 0x22, 0x33, 0x44], zeroChecksum: true);
        var zeroValidation = engine.Validate(
            Plan([new MutationOp(MutationKind.Insert, zero.Length, Data: [0x55])]),
            View(zero));
        Assert.True(zeroValidation.IsValid, zeroValidation.FailureCode);
        var zeroResult = zeroValidation.Preview!.FramedBytes!.Value.ToArray();
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(zeroResult.AsSpan(34 + 6, 2)));
        Assert.Equal(zeroResult.Length - 34, BinaryPrimitives.ReadUInt16BigEndian(zeroResult.AsSpan(34 + 4, 2)));
    }

    [Fact]
    public void Udp_LengthOverflow_IsBlocked()
    {
        var frame = EthIpv4Udp([0x11, 0x22, 0x33, 0x44]);
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: new byte[65527])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, View(frame));

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.LENGTH_OVERFLOW", validation.FailureCode);
        Assert.Contains(validation.Issues, issue => issue.RepairerId == "UdpRepairer");
    }

    [Fact]
    public void Tcp_VariableLength_WithoutFlowKey_IsFailClosed()
    {
        var frame = EthIpv4Tcp(Encoding.ASCII.GetBytes("abcd"));
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x01])]);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, new RawPacketView(frame, null, PacketDirection.Outbound, 1, Now));

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.TCP_SEQ_UNREPAIRABLE", validation.FailureCode);
        Assert.Contains(validation.Issues, issue => issue.RepairerId == "TcpRepairer" && issue.Severity == ModificationIssueSeverity.Error);
    }

    [Fact]
    public void Tcp_VariableLength_RecordsSequenceAdjustment()
    {
        var table = new SequenceAdjustmentTable();
        var engine = new ModificationEngine(clock: new FakeClock(Now), repairers: ProtocolRepairerRegistry.CreateDefault(table));
        var frame = EthIpv4Tcp(Encoding.ASCII.GetBytes("abcd"), seq: 1000, ack: 5000);
        var plan = Plan([new MutationOp(MutationKind.Insert, frame.Length, Data: [0x01, 0x02])]);

        var validation = engine.Validate(plan, View(frame));

        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.Equal(2, table.DeltaAt(Flow(), PacketDirection.Outbound, 1000));
        var patch = table.Patch(Flow(), PacketDirection.Outbound, 1000, 5000, Now);
        Assert.NotNull(patch);
        Assert.Equal(1002u, patch.Value.Sequence);
        Assert.Equal(5000u, patch.Value.Acknowledgment);
    }

    [Fact]
    public void Tcp_SequenceTableOverflow_IsBlocked()
    {
        var table = new SequenceAdjustmentTable();
        for (var i = 1; i <= SequenceAdjustmentTable.MaxIntervalsPerDirection; i++)
        {
            Assert.True(table.Record(Flow(), PacketDirection.Outbound, (uint)i * 10, 1, Now));
        }

        var repairer = new TcpRepairer(table);
        var original = EthIpv4Tcp(Encoding.ASCII.GetBytes("abcd"), seq: 9999);
        var modified = EthIpv4Tcp(Encoding.ASCII.GetBytes("abcde"), seq: 9999);
        var context = new RepairContext(
            original,
            modified.AsSpan(),
            [],
            new RepairOptions(),
            ProtocolId.Tcp,
            Flow(),
            PacketDirection.Outbound,
            Now);

        var result = repairer.Repair(in context);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("MOD.SEQ_TABLE_OVERFLOW", issue.Code);
        Assert.Equal(ModificationIssueSeverity.Blocker, issue.Severity);
        Assert.Equal("TcpRepairer", issue.RepairerId);
    }

    [Fact]
    public void SequenceTable_CumulativeDeltaPatchResetAndTtl()
    {
        var table = new SequenceAdjustmentTable();
        var flow = Flow();
        Assert.True(table.Record(flow, PacketDirection.Outbound, 1000, 5, Now));
        Assert.True(table.Record(flow, PacketDirection.Outbound, 2000, -2, Now));
        Assert.Equal(5, table.DeltaAt(flow, PacketDirection.Outbound, 1500));
        Assert.Equal(3, table.DeltaAt(flow, PacketDirection.Outbound, 2500));
        Assert.Equal(0, table.DeltaAt(flow, PacketDirection.Outbound, 999));
        Assert.True(table.Record(flow, PacketDirection.Inbound, 3000, 4, Now));

        var patch = table.Patch(flow, PacketDirection.Outbound, 2500, 4000, Now);
        Assert.NotNull(patch);
        Assert.Equal(2503u, patch.Value.Sequence);
        Assert.Equal(4004u, patch.Value.Acknowledgment);
        Assert.Null(table.Patch(flow, PacketDirection.Outbound, 900, 4000, Now));

        var late = Now + SequenceAdjustmentTable.Ttl + TimeSpan.FromSeconds(1);
        _ = table.Patch(flow, PacketDirection.Outbound, 2500, null, late);
        Assert.Equal(0, table.Count);

        Assert.True(table.Record(flow, PacketDirection.Outbound, 1000, 5, Now));
        Assert.True(table.Record(flow, PacketDirection.Inbound, 3000, 4, Now));
        table.Reset(flow);
        Assert.Equal(0, table.Count);
    }

    [Fact]
    public void SequenceTable_OverflowsPerDirection()
    {
        var table = new SequenceAdjustmentTable();
        var flow = Flow();
        for (var i = 1; i <= SequenceAdjustmentTable.MaxIntervalsPerDirection; i++)
        {
            Assert.True(table.Record(flow, PacketDirection.Outbound, (uint)i * 10, 1, Now));
        }

        Assert.False(table.Record(flow, PacketDirection.Outbound, 9999, 1, Now));
        Assert.Equal(SequenceAdjustmentTable.MaxIntervalsPerDirection, table.CountFor(flow, PacketDirection.Outbound));
        Assert.True(table.Record(flow, PacketDirection.Inbound, 10, 1, Now));
    }

    [Fact]
    public void Registry_RunsInOrder_AndIsolatesFailures()
    {
        var order = new List<string>();
        var registry = new ProtocolRepairerRegistry();
        registry.Register(new RecordingRepairer("late", 300, order));
        registry.Register(new RecordingRepairer("early", 100, order));
        registry.Register(new ThrowingRepairer("boom", 150));

        string[] expectedOrder = ["early", "boom", "late"];
        Assert.Equal(expectedOrder, registry.Repairers.Select(item => item.Id).ToArray());

        var frame = new byte[] { 1, 2, 3, 4 };
        var context = new RepairContext(
            frame,
            frame.AsSpan(),
            [],
            new RepairOptions(),
            ProtocolId.Unknown,
            null,
            PacketDirection.Unknown,
            Now);
        var result = registry.Run(in context);

        string[] expectedRan = ["early"];
        Assert.Equal(expectedRan, order);
        var issue = Assert.Single(result.Issues);
        Assert.Equal("MOD.REPAIRER_FAILED", issue.Code);
        Assert.Equal("boom", issue.RepairerId);
        Assert.Equal(ModificationIssueSeverity.Error, issue.Severity);
    }

    [Fact]
    public void Registry_RegisterOverwrites_AndUnregisterChecksOwner()
    {
        var order = new List<string>();
        var registry = new ProtocolRepairerRegistry();
        registry.Register(new RecordingRepairer("same", 100, order), "plugin-a");
        registry.Register(new RecordingRepairer("same", 50, order), "plugin-b");

        var single = Assert.Single(registry.Repairers);
        Assert.Equal(50, single.Order);
        Assert.False(registry.Unregister("same", "plugin-a"));
        Assert.True(registry.Unregister("same", "plugin-b"));
        Assert.Empty(registry.Repairers);
    }

    private static byte[] Http2PrefaceWithSettings()
    {
        // 24 字节前言 + SETTINGS 帧（MAX_CONCURRENT_STREAMS=100）。
        byte[] settingsPayload = [0x00, 0x03, 0x00, 0x00, 0x00, 0x64];
        var payload = new byte[24 + 9 + settingsPayload.Length];
        "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.CopyTo(payload);
        payload[24 + 3] = 0x04;
        payload[24 + 2] = (byte)settingsPayload.Length;
        settingsPayload.CopyTo(payload, 24 + 9);
        return payload;
    }

    private static ModificationPlan Plan(IReadOnlyList<MutationOp> ops, RepairOptions? repair = null) =>
        new(
            Guid.NewGuid(),
            null,
            SessionId: 5,
            SourcePacketId: 1,
            SourceExchangeId: null,
            MutationPlane.RawPacket,
            ModificationChannel.RawInterceptModify,
            ops,
            repair ?? new RepairOptions(),
            [1],
            null,
            null,
            Now,
            null);

    private static RawPacketView View(byte[] frame, FlowKey? flow = null) =>
        new(frame, flow ?? Flow(), PacketDirection.Outbound, 1, Now);

    private static FlowKey Flow() =>
        new(ProtocolId.Tcp, IPAddress.Parse("192.0.2.10"), 12345, IPAddress.Parse("198.51.100.7"), 80);

    private static FlowKey FlowV6() =>
        new(ProtocolId.Tcp, IPAddress.Parse("2001:db8::1"), 12345, IPAddress.Parse("2001:db8::2"), 80);

    private static byte[] EthIpv4Tcp(ReadOnlySpan<byte> payload, uint seq = 1000, uint ack = 5000, bool fragment = false)
    {
        var frame = new byte[14 + 20 + 20 + payload.Length];
        frame[5] = 0x02;
        frame[6] = 0x02;
        frame[11] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12, 2), 0x0800);

        var ip = frame.AsSpan(14, 20);
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip[2..4], (ushort)(20 + 20 + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(ip[4..6], 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(ip[6..8], (ushort)(fragment ? 0x2000 : 0x4000));
        ip[8] = 64;
        ip[9] = 6;
        SrcIp.CopyTo(ip[12..16]);
        DstIp.CopyTo(ip[16..20]);
        BinaryPrimitives.WriteUInt16BigEndian(ip[10..12], Finish(Sum16(ip)));

        var tcp = frame.AsSpan(34, 20);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[0..2], 12345);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[2..4], 80);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[4..8], seq);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[8..12], ack);
        tcp[12] = 0x50;
        tcp[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(tcp[14..16], 65535);
        payload.CopyTo(frame.AsSpan(TcpPayloadOffset));

        var segment = frame.AsSpan(34);
        uint sum = 0;
        sum += Sum16(SrcIp);
        sum += Sum16(DstIp);
        sum += 6;
        sum += (uint)segment.Length;
        sum += Sum16(segment);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(34 + 16, 2), Finish(sum));
        return frame;
    }

    private static byte[] EthIpv6Tcp(ReadOnlySpan<byte> payload, bool fragmentExtension = false)
    {
        var extLength = fragmentExtension ? 8 : 0;
        var frame = new byte[14 + 40 + extLength + 20 + payload.Length];
        frame[5] = 0x02;
        frame[6] = 0x02;
        frame[11] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12, 2), 0x86DD);

        var ip = frame.AsSpan(14, 40);
        ip[0] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(ip[4..6], (ushort)(extLength + 20 + payload.Length));
        ip[6] = (byte)(fragmentExtension ? 44 : 6);
        ip[7] = 64;
        SrcIp6.CopyTo(ip[8..24]);
        DstIp6.CopyTo(ip[24..40]);

        var tcpOffset = 14 + 40 + extLength;
        if (fragmentExtension)
        {
            var fragment = frame.AsSpan(54, 8);
            fragment[0] = 6;
            fragment[1] = 0;
            BinaryPrimitives.WriteUInt16BigEndian(fragment[2..4], 0x0001);
        }

        var tcp = frame.AsSpan(tcpOffset, 20);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[0..2], 12345);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[2..4], 80);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[4..8], 1000);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[8..12], 5000);
        tcp[12] = 0x50;
        tcp[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(tcp[14..16], 65535);
        payload.CopyTo(frame.AsSpan(tcpOffset + 20));

        var segment = frame.AsSpan(tcpOffset);
        uint sum = 0;
        sum += Sum16(SrcIp6);
        sum += Sum16(DstIp6);
        sum += (uint)(segment.Length >> 16);
        sum += (uint)(segment.Length & 0xFFFF);
        sum += 6;
        sum += Sum16(segment);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(tcpOffset + 16, 2), Finish(sum));
        return frame;
    }

    private static byte[] EthIpv4Udp(ReadOnlySpan<byte> payload, bool zeroChecksum = false)
    {
        var frame = new byte[14 + 20 + 8 + payload.Length];
        frame[5] = 0x02;
        frame[6] = 0x02;
        frame[11] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12, 2), 0x0800);

        var ip = frame.AsSpan(14, 20);
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip[2..4], (ushort)(20 + 8 + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(ip[4..6], 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(ip[6..8], 0x4000);
        ip[8] = 64;
        ip[9] = 17;
        SrcIp.CopyTo(ip[12..16]);
        DstIp.CopyTo(ip[16..20]);
        BinaryPrimitives.WriteUInt16BigEndian(ip[10..12], Finish(Sum16(ip)));

        var udp = frame.AsSpan(34, 8);
        BinaryPrimitives.WriteUInt16BigEndian(udp[0..2], 5353);
        BinaryPrimitives.WriteUInt16BigEndian(udp[2..4], 53);
        BinaryPrimitives.WriteUInt16BigEndian(udp[4..6], (ushort)(8 + payload.Length));
        payload.CopyTo(frame.AsSpan(42));

        if (!zeroChecksum)
        {
            var segment = frame.AsSpan(34);
            uint sum = 0;
            sum += Sum16(SrcIp);
            sum += Sum16(DstIp);
            sum += 17;
            sum += (uint)segment.Length;
            sum += Sum16(segment);
            var value = Finish(sum);
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(34 + 6, 2), value == 0 ? (ushort)0xFFFF : value);
        }

        return frame;
    }

    private static uint Sum16(ReadOnlySpan<byte> bytes)
    {
        uint sum = 0;
        for (var i = 0; i + 1 < bytes.Length; i += 2)
        {
            sum += BinaryPrimitives.ReadUInt16BigEndian(bytes[i..]);
        }

        if ((bytes.Length & 1) == 1)
        {
            sum += (uint)bytes[^1] << 8;
        }

        return sum;
    }

    private static ushort Finish(uint sum)
    {
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return (ushort)~sum;
    }

    private static bool Ipv4ChecksumValid(byte[] frame)
    {
        var header = frame.AsSpan(14, (frame[14] & 0x0F) * 4);
        var sum = Sum16(header);
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return sum == 0xFFFF;
    }

    private static bool TcpChecksumValidV4(byte[] frame)
    {
        var ip = frame.AsSpan(14);
        var ihl = (ip[0] & 0x0F) * 4;
        var transportOffset = 14 + ihl;
        var segment = frame.AsSpan(transportOffset);
        uint sum = 0;
        sum += Sum16(ip[12..16]);
        sum += Sum16(ip[16..20]);
        sum += 6;
        sum += (uint)segment.Length;
        sum += Sum16(segment);
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return sum == 0xFFFF;
    }

    private static bool TcpChecksumValidV6(byte[] frame)
    {
        var ip = frame.AsSpan(14);
        var next = ip[6];
        var transportOffset = 54;
        if (next == 44)
        {
            transportOffset += 8;
        }

        var segment = frame.AsSpan(transportOffset);
        uint sum = 0;
        sum += Sum16(ip[8..24]);
        sum += Sum16(ip[24..40]);
        sum += (uint)(segment.Length >> 16);
        sum += (uint)(segment.Length & 0xFFFF);
        sum += 6;
        sum += Sum16(segment);
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return sum == 0xFFFF;
    }

    private static bool UdpChecksumValidV4(byte[] frame)
    {
        var ip = frame.AsSpan(14);
        var segment = frame.AsSpan(34);
        uint sum = 0;
        sum += Sum16(ip[12..16]);
        sum += Sum16(ip[16..20]);
        sum += 17;
        sum += (uint)segment.Length;
        sum += Sum16(segment);
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return sum == 0xFFFF;
    }

    private sealed class RecordingRepairer(string id, int order, List<string> orderLog) : IProtocolRepairer
    {
        public string Id => id;

        public ProtocolId Protocol => ProtocolId.Custom;

        public int Order => order;

        public bool CanRepair(in RepairContext ctx) => true;

        public RepairResult Repair(in RepairContext ctx)
        {
            orderLog.Add(id);
            return RepairResult.Unchanged();
        }
    }

    private sealed class ThrowingRepairer(string id, int order) : IProtocolRepairer
    {
        public string Id => id;

        public ProtocolId Protocol => ProtocolId.Custom;

        public int Order => order;

        public bool CanRepair(in RepairContext ctx) => true;

        public RepairResult Repair(in RepairContext ctx) => throw new InvalidOperationException("boom");
    }
}
