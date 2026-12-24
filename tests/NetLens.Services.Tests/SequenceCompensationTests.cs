namespace NetLens.Services.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Text;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Flows;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// TCP 序号补偿表生命周期与后续包补偿（主文档 §13.4.3）：<see cref="SequenceAdjustmentTable.ResetFlow"/> 双向清表、
/// <see cref="TcpSequenceCompensator"/> 修正后续包 seq/ack 并重算校验和、无法定位区间 fail-closed、
/// 改包引擎默认修复器链与 <see cref="ModificationEngine.CompensateSequence"/> 共用同一张表，流表淘汰钩子自动清表。
/// </summary>
public sealed class SequenceCompensationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] SrcIp = [192, 0, 2, 10];
    private static readonly byte[] DstIp = [198, 51, 100, 7];
    private const int TcpOffset = 34;
    private const int TcpPayloadOffset = 54;

    [Fact]
    public void Compensate_NotApplicable_ForMissingFlowKeyOrNonTcp()
    {
        var table = new SequenceAdjustmentTable();
        var compensator = new TcpSequenceCompensator(table, new FakeClock(Now));
        var frame = TcpFrame("hello", seq: 1000, ack: 5000);

        var noFlow = compensator.Compensate(new RawPacketView(frame, null, PacketDirection.Outbound, 1, Now));
        Assert.Equal(SequenceCompensationStatus.NotApplicable, noFlow.Status);
        Assert.False(noFlow.IsCompensated);
        Assert.Null(noFlow.Patch);
        Assert.NotNull(noFlow.Reason);
        Assert.Equal(frame, noFlow.Frame.ToArray());

        var udp = UdpFrame("hello");
        var notTcp = compensator.Compensate(new RawPacketView(udp, Flow(), PacketDirection.Outbound, 2, Now));
        Assert.Equal(SequenceCompensationStatus.NotApplicable, notTcp.Status);
        Assert.Equal(udp, notTcp.Frame.ToArray());
    }

    [Fact]
    public void Compensate_Unchanged_WhenNoAdjustmentRecorded()
    {
        var table = new SequenceAdjustmentTable();
        var compensator = new TcpSequenceCompensator(table, new FakeClock(Now));
        var frame = TcpFrame("hello", seq: 1000, ack: 5000);

        var result = compensator.Compensate(new RawPacketView(frame, Flow(), PacketDirection.Outbound, 1, Now));

        Assert.Equal(SequenceCompensationStatus.Unchanged, result.Status);
        Assert.NotNull(result.Patch);
        Assert.Equal(1000u, result.Patch!.Value.Sequence);
        Assert.Equal(frame, result.Frame.ToArray());
    }

    [Fact]
    public void Compensate_PatchesSequenceAckAndRecomputesChecksum()
    {
        var table = new SequenceAdjustmentTable();
        var compensator = new TcpSequenceCompensator(table, new FakeClock(Now));
        var flow = Flow();
        Assert.True(table.Record(flow, PacketDirection.Outbound, 1000, 5, Now));
        Assert.True(table.Record(flow, PacketDirection.Inbound, 5000, 3, Now));
        var frame = TcpFrame("next", seq: 2000, ack: 5000);

        var result = compensator.Compensate(new RawPacketView(frame, flow, PacketDirection.Outbound, 1, Now));

        Assert.Equal(SequenceCompensationStatus.Compensated, result.Status);
        Assert.True(result.IsCompensated);
        Assert.Equal(2005u, result.Patch!.Value.Sequence);
        Assert.Equal(5003u, result.Patch.Value.Acknowledgment);
        var patched = result.Frame.ToArray();
        Assert.Equal(2005u, BinaryPrimitives.ReadUInt32BigEndian(patched.AsSpan(TcpOffset + 4, 4)));
        Assert.Equal(5003u, BinaryPrimitives.ReadUInt32BigEndian(patched.AsSpan(TcpOffset + 8, 4)));
        Assert.True(TcpChecksumValid(patched));
        Assert.Equal(2000u, BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(TcpOffset + 4, 4)));
    }

    [Fact]
    public void Compensate_Failed_WhenSequencePrecedesFirstInterval()
    {
        var table = new SequenceAdjustmentTable();
        var compensator = new TcpSequenceCompensator(table, new FakeClock(Now));
        var flow = Flow();
        Assert.True(table.Record(flow, PacketDirection.Outbound, 1000, 5, Now));
        var frame = TcpFrame("older", seq: 900, ack: 0);

        var result = compensator.Compensate(new RawPacketView(frame, flow, PacketDirection.Outbound, 1, Now));

        Assert.Equal(SequenceCompensationStatus.Failed, result.Status);
        Assert.True(result.IsFailed);
        Assert.Null(result.Patch);
        Assert.NotNull(result.Reason);
        Assert.Equal(frame, result.Frame.ToArray());
    }

    [Fact]
    public void ResetFlow_ClearsBothOrientations()
    {
        var table = new SequenceAdjustmentTable();
        var flow = Flow();
        Assert.True(table.Record(flow, PacketDirection.Outbound, 1000, 5, Now));
        Assert.True(table.Record(flow.Reverse(), PacketDirection.Inbound, 2000, -2, Now));

        var removed = table.ResetFlow(flow);

        Assert.Equal(2, removed);
        Assert.Equal(0, table.Count);
        Assert.Equal(0, table.CountFor(flow, PacketDirection.Outbound));
        Assert.Equal(0, table.CountFor(flow.Reverse(), PacketDirection.Inbound));
        Assert.Equal(0, table.ResetFlow(flow));
    }

    [Fact]
    public void Engine_Preview_RecordsAdjustment_AndCompensatesSubsequentPacket()
    {
        const string Head = "POST /api HTTP/1.1\r\nHost: x\r\nContent-Length: 2\r\n\r\n";
        var payload = Encoding.ASCII.GetBytes(Head + "hi");
        var frame = TcpFrame(payload, seq: 1000, ack: 5000);
        var flow = Flow();
        var plan = new ModificationPlan(
            Guid.NewGuid(),
            null,
            SessionId: 1,
            SourcePacketId: null,
            SourceExchangeId: null,
            MutationPlane.RawPacket,
            ModificationChannel.RawInterceptModify,
            [new MutationOp(MutationKind.Replace, TcpPayloadOffset + Head.Length, DeleteLength: 2, Data: Encoding.ASCII.GetBytes("hello"))],
            new RepairOptions(),
            null,
            null,
            null,
            Now,
            null);
        var engine = new ModificationEngine(clock: new FakeClock(Now));

        var validation = engine.Validate(plan, new RawPacketView(frame, flow, PacketDirection.Outbound, 1, Now));

        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.Equal(3, validation.Preview!.LengthDelta);
        Assert.Equal(1, engine.Sequences.CountFor(flow, PacketDirection.Outbound));

        var next = TcpFrame("next", seq: 3000, ack: 5000);
        var compensated = engine.CompensateSequence(new RawPacketView(next, flow, PacketDirection.Outbound, 2, Now));
        Assert.Equal(SequenceCompensationStatus.Compensated, compensated.Status);
        Assert.Equal(3003u, compensated.Patch!.Value.Sequence);
        Assert.Equal(5000u, compensated.Patch.Value.Acknowledgment);
        var patched = compensated.Frame.ToArray();
        Assert.Equal(3003u, BinaryPrimitives.ReadUInt32BigEndian(patched.AsSpan(TcpOffset + 4, 4)));
        Assert.True(TcpChecksumValid(patched));

        engine.Sequences.ResetFlow(flow);
        Assert.Equal(0, engine.Sequences.CountFor(flow, PacketDirection.Outbound));
        var afterReset = engine.CompensateSequence(new RawPacketView(next, flow, PacketDirection.Outbound, 3, Now));
        Assert.Equal(SequenceCompensationStatus.Unchanged, afterReset.Status);
    }

    [Fact]
    public void FlowTableEviction_ResetsSharedSequenceTable()
    {
        var table = new SequenceAdjustmentTable();
        var flows = new FlowTable(capacity: 1, onEvicted: key => table.ResetFlow(key));
        var first = Flow();
        var second = new FlowKey(ProtocolId.Tcp, IPAddress.Parse("192.0.2.20"), 40000, IPAddress.Parse("198.51.100.9"), 8080);
        Assert.True(table.Record(first, PacketDirection.Outbound, 1000, 5, Now));
        Assert.True(table.Record(first.Reverse(), PacketDirection.Inbound, 5000, 2, Now));
        Assert.True(table.Record(second, PacketDirection.Outbound, 7000, 4, Now));

        _ = flows.Ingest(new FlowPacket(first, ProtocolId.Unknown, Now, 60));
        _ = flows.Ingest(new FlowPacket(second, ProtocolId.Unknown, Now.AddSeconds(1), 60));

        Assert.Equal(1, flows.EvictedCount);
        Assert.Equal(0, table.CountFor(first, PacketDirection.Outbound));
        Assert.Equal(0, table.CountFor(first.Reverse(), PacketDirection.Inbound));
        Assert.Equal(1, table.CountFor(second, PacketDirection.Outbound));
        Assert.Equal(1, table.Count);
    }

    private static FlowKey Flow() =>
        new(ProtocolId.Tcp, IPAddress.Parse("192.0.2.10"), 12345, IPAddress.Parse("198.51.100.7"), 80);

    private static byte[] TcpFrame(string payload, uint seq, uint ack) =>
        TcpFrame(Encoding.ASCII.GetBytes(payload), seq, ack);

    private static byte[] UdpFrame(string payload) => UdpFrame(Encoding.ASCII.GetBytes(payload));

    private static byte[] TcpFrame(ReadOnlySpan<byte> payload, uint seq, uint ack)
    {
        var frame = new byte[TcpPayloadOffset + payload.Length];
        frame[5] = 0x02;
        frame[6] = 0x02;
        frame[11] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12, 2), 0x0800);

        var ip = frame.AsSpan(14, 20);
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip[2..4], (ushort)(20 + 20 + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(ip[4..6], 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(ip[6..8], 0x4000);
        ip[8] = 64;
        ip[9] = 6;
        SrcIp.CopyTo(ip[12..16]);
        DstIp.CopyTo(ip[16..20]);
        BinaryPrimitives.WriteUInt16BigEndian(ip[10..12], Finish(Sum16(ip)));

        var tcp = frame.AsSpan(TcpOffset, 20);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[0..2], 12345);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[2..4], 80);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[4..8], seq);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[8..12], ack);
        tcp[12] = 0x50;
        tcp[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(tcp[14..16], 65535);
        payload.CopyTo(frame.AsSpan(TcpPayloadOffset));

        var segment = frame.AsSpan(TcpOffset);
        uint sum = Sum16(SrcIp) + Sum16(DstIp) + 6 + (uint)segment.Length + Sum16(segment);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(TcpOffset + 16, 2), Finish(sum));
        return frame;
    }

    private static byte[] UdpFrame(ReadOnlySpan<byte> payload)
    {
        var frame = new byte[14 + 20 + 8 + payload.Length];
        frame[5] = 0x02;
        frame[6] = 0x02;
        frame[11] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12, 2), 0x0800);
        var ip = frame.AsSpan(14, 20);
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip[2..4], (ushort)(20 + 8 + payload.Length));
        ip[8] = 64;
        ip[9] = 17;
        SrcIp.CopyTo(ip[12..16]);
        DstIp.CopyTo(ip[16..20]);
        var udp = frame.AsSpan(34, 8);
        BinaryPrimitives.WriteUInt16BigEndian(udp[0..2], 12345);
        BinaryPrimitives.WriteUInt16BigEndian(udp[2..4], 53);
        BinaryPrimitives.WriteUInt16BigEndian(udp[4..6], (ushort)(8 + payload.Length));
        payload.CopyTo(frame.AsSpan(42));
        return frame;
    }

    private static uint Sum16(ReadOnlySpan<byte> bytes)
    {
        uint sum = 0;
        for (var i = 0; i + 1 < bytes.Length; i += 2)
        {
            sum += BinaryPrimitives.ReadUInt16BigEndian(bytes[i..]);
        }

        if ((bytes.Length & 1) != 0)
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

    private static bool TcpChecksumValid(byte[] frame)
    {
        var segment = frame.AsSpan(TcpOffset);
        var stored = BinaryPrimitives.ReadUInt16BigEndian(segment[16..]);
        uint sum = Sum16(SrcIp) + Sum16(DstIp) + 6 + (uint)segment.Length + Sum16(segment);
        return Finish(sum) == 0 && stored != 0;
    }
}
