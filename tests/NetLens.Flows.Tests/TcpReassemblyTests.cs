namespace NetLens.Flows.Tests;

using System.Text;
using NetLens.Modules.Flows;
using Xunit;

public sealed class TcpReassemblyTests
{
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void InOrderSegments_ReassembleContiguously()
    {
        var reassembler = new TcpReassembler();
        var first = reassembler.Feed(Segment(1000, "GET "));
        var second = reassembler.Feed(Segment(1004, "/ HTTP/1.1\r\n\r\n"));

        Assert.Equal(4, first.NewBytes);
        Assert.False(first.OutOfOrder);
        Assert.False(first.IsRetransmission);
        Assert.False(first.GapDetected);
        Assert.Equal(14, second.NewBytes);
        Assert.Equal(1018, reassembler.NextExpectedSeq);
        Assert.Equal("GET / HTTP/1.1\r\n\r\n", Text(reassembler.Contiguous));
        Assert.Empty(reassembler.Gaps);
    }

    [Fact]
    public void OutOfOrderSegment_IsBufferedWithGap_ThenDrainedWhenGapFilled()
    {
        var reassembler = new TcpReassembler();
        _ = reassembler.Feed(Segment(1000, "He"));
        var late = reassembler.Feed(Segment(1005, "World"));
        Assert.True(late.OutOfOrder);
        Assert.True(late.GapDetected);
        Assert.Equal(1002, late.GapStart);
        Assert.Equal(1005, late.GapEnd);
        Assert.Equal(0, late.NewBytes);
        Assert.Equal(1, reassembler.PendingSegments);
        var gap = Assert.Single(reassembler.Gaps);
        Assert.Equal(new StreamGap(1002, 1005), gap);

        var fill = reassembler.Feed(Segment(1002, "llo"));
        Assert.False(fill.OutOfOrder);
        Assert.Equal(8, fill.NewBytes);
        Assert.Equal("HelloWorld", Text(reassembler.Contiguous));
        Assert.Empty(reassembler.Gaps);
        Assert.Equal(0, reassembler.PendingSegments);
    }

    [Fact]
    public void Retransmission_AndPartialOverlap_AreTrimmed()
    {
        var reassembler = new TcpReassembler();
        _ = reassembler.Feed(Segment(1000, "Hello"));

        var duplicate = reassembler.Feed(Segment(1000, "Hello"));
        Assert.True(duplicate.IsRetransmission);
        Assert.Equal(0, duplicate.NewBytes);
        Assert.Equal("Hello", Text(reassembler.Contiguous));

        var overlap = reassembler.Feed(Segment(1003, "lo!!"));
        Assert.True(overlap.IsRetransmission);
        Assert.Equal(2, overlap.NewBytes);
        Assert.Equal("Hello!!", Text(reassembler.Contiguous));
        Assert.Equal(1007, reassembler.NextExpectedSeq);
    }

    [Fact]
    public void SequenceWrapAround_ReassemblesAcrossUintBoundary()
    {
        var reassembler = new TcpReassembler();
        _ = reassembler.Feed(Segment(0xFFFFFFF8u, "ABCDEFGH"));
        var wrapped = reassembler.Feed(Segment(0x00000000u, "IJKL"));

        Assert.False(wrapped.OutOfOrder);
        Assert.Equal(4, wrapped.NewBytes);
        Assert.Equal("ABCDEFGHIJKL", Text(reassembler.Contiguous));
    }

    [Fact]
    public void SynConsumesOneSequenceNumber_ThenDataIsContiguous()
    {
        var reassembler = new TcpReassembler();
        var syn = reassembler.Feed(new TcpSegment(999, 0, TcpFlags.Syn, 65535, ReadOnlyMemory<byte>.Empty, Epoch));
        Assert.Equal(0, syn.NewBytes);
        Assert.Equal(1000, reassembler.NextExpectedSeq);

        var data = reassembler.Feed(Segment(1000, "Hi"));
        Assert.Equal(2, data.NewBytes);
        Assert.Equal("Hi", Text(reassembler.Contiguous));
    }

    [Fact]
    public void GapRemainsUntilFilled_AndPendingDrainsAfterFill()
    {
        var reassembler = new TcpReassembler();
        _ = reassembler.Feed(Segment(1000, "AA"));
        _ = reassembler.Feed(Segment(1010, "CC"));
        Assert.Equal(new StreamGap(1002, 1010), Assert.Single(reassembler.Gaps));

        var fill = reassembler.Feed(Segment(1002, "BBBBBBBB"));
        Assert.Equal(10, fill.NewBytes);
        Assert.Equal("AABBBBBBBBCC", Text(reassembler.Contiguous));
        Assert.Empty(reassembler.Gaps);
    }

    [Fact]
    public void MaxBufferedBytes_TrimsOldDataKeepingTail()
    {
        var reassembler = new TcpReassembler(maxBufferedBytes: 8, keepTail: 4);
        _ = reassembler.Feed(Segment(0, "0123456789AB"));

        Assert.Equal(4, reassembler.BufferedBytes);
        Assert.Equal(8, reassembler.BufferStartSeq);
        Assert.Equal("89AB", Text(reassembler.Contiguous));
        Assert.Equal("89", Text(reassembler.ReadContiguous(8, 2)));
        Assert.Equal("89AB", Text(reassembler.ReadContiguous(0, 4)));
    }

    [Fact]
    public void Prune_DropsPrefixButKeepsRequestedTail()
    {
        var reassembler = new TcpReassembler();
        _ = reassembler.Feed(Segment(0, "0123456789"));
        reassembler.Prune(4, 2);

        Assert.Equal(4, reassembler.BufferStartSeq);
        Assert.Equal("456789", Text(reassembler.Contiguous));
        Assert.Equal("456", Text(reassembler.ReadContiguous(4, 3)));
    }

    private static TcpSegment Segment(uint sequence, string payload) =>
        new(sequence, 0, TcpFlags.Ack | TcpFlags.Psh, 65535, Encoding.ASCII.GetBytes(payload), Epoch);

    private static string Text(ReadOnlyMemory<byte> bytes) => Encoding.ASCII.GetString(bytes.Span);
}
