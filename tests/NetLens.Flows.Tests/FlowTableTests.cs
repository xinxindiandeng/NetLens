namespace NetLens.Flows.Tests;

using System.Net;
using System.Text;
using NetLens.Kernel.Models;
using NetLens.Modules.Flows;
using Xunit;

public sealed class FlowTableTests
{
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly IPAddress Client = IPAddress.Parse("10.0.0.1");
    private static readonly IPAddress Server = IPAddress.Parse("10.0.0.2");

    [Fact]
    public void TcpFlow_TracksDirectionsStateAndReassembledStreams()
    {
        var table = new FlowTable();
        var forward = new FlowKey(ProtocolId.Tcp, Client, 12345, Server, 80);
        var reverse = forward.Reverse();

        var syn = table.Ingest(new FlowPacket(forward, ProtocolId.Unknown, Epoch, 54, Segment(1000, TcpFlags.Syn, "")));
        Assert.Equal(FlowState.SynSent, syn.State);

        var synAck = table.Ingest(new FlowPacket(reverse, ProtocolId.Unknown, Epoch.AddMilliseconds(1), 54, Segment(5000, TcpFlags.Syn | TcpFlags.Ack, "")));
        Assert.Equal(syn.Id, synAck.Id);
        Assert.Equal(FlowState.Established, synAck.State);

        _ = table.Ingest(new FlowPacket(forward, ProtocolId.Http1, Epoch.AddMilliseconds(2), 100, Segment(1001, TcpFlags.Ack | TcpFlags.Psh, "GET / HTTP/1.1\r\n\r\n")));
        _ = table.Ingest(new FlowPacket(reverse, ProtocolId.Http1, Epoch.AddMilliseconds(3), 80, Segment(5001, TcpFlags.Ack | TcpFlags.Psh, "HTTP/1.1 200 OK\r\n\r\n")));
        var last = table.Ingest(new FlowPacket(forward, ProtocolId.Http1, Epoch.AddMilliseconds(4), 54, Segment(1019, TcpFlags.Fin | TcpFlags.Ack, "")));

        Assert.Equal(FlowState.FinWait, last.State);
        Assert.Equal(ProtocolId.Http1, last.Application);
        Assert.Equal(5, last.Packets);
        Assert.Equal(54 + 100 + 54, last.BytesUp);
        Assert.Equal(54 + 80, last.BytesDown);

        Assert.True(table.TryGetStream(last.Id, out var stream));
        Assert.Equal("GET / HTTP/1.1\r\n\r\n", Encoding.ASCII.GetString(stream.Forward.Span));
        Assert.Equal("HTTP/1.1 200 OK\r\n\r\n", Encoding.ASCII.GetString(stream.Reverse.Span));
        Assert.Empty(stream.Datagrams);
    }

    [Fact]
    public void UdpFlow_CollectsDatagramsInBothDirections()
    {
        var table = new FlowTable();
        var forward = new FlowKey(ProtocolId.Udp, Client, 53000, Server, 53);
        var reverse = forward.Reverse();
        var query = Encoding.ASCII.GetBytes("query");
        var answer = Encoding.ASCII.GetBytes("answer");

        var snapshot = table.Ingest(new FlowPacket(forward, ProtocolId.Dns, Epoch, 40, UdpPayload: query));
        _ = table.Ingest(new FlowPacket(reverse, ProtocolId.Dns, Epoch.AddMilliseconds(5), 50, UdpPayload: answer));

        Assert.True(table.TryGetStream(snapshot.Id, out var stream));
        Assert.Equal(2, stream.Datagrams.Count);
        Assert.Equal(FlowDirection.Forward, stream.Datagrams[0].Direction);
        Assert.Equal(FlowDirection.Reverse, stream.Datagrams[1].Direction);
        Assert.Equal("query", Encoding.ASCII.GetString(stream.Datagrams[0].Payload.Span));
        Assert.Equal("answer", Encoding.ASCII.GetString(stream.Datagrams[1].Payload.Span));
        Assert.Empty(stream.Forward.ToArray());
    }

    [Fact]
    public void CapacityExceeded_EvictsOldestFlow()
    {
        var table = new FlowTable(capacity: 1);
        var first = table.Ingest(new FlowPacket(new FlowKey(ProtocolId.Tcp, Client, 1000, Server, 80), ProtocolId.Unknown, Epoch, 60));
        var second = table.Ingest(new FlowPacket(new FlowKey(ProtocolId.Tcp, Client, 1001, Server, 80), ProtocolId.Unknown, Epoch.AddSeconds(1), 60));

        Assert.Equal(1, table.Count);
        Assert.Equal(1, table.EvictedCount);
        Assert.Null(table.Get(first.Id));
        Assert.NotNull(table.Get(second.Id));
        Assert.False(table.TryGetStream(first.Id, out _));
    }

    [Fact]
    public void CapacityExceeded_InvokesEvictionHookWithCanonicalKey()
    {
        var evicted = new List<FlowKey>();
        var table = new FlowTable(capacity: 1, onEvicted: key => evicted.Add(key));
        var first = new FlowKey(ProtocolId.Tcp, Client, 1000, Server, 80);
        _ = table.Ingest(new FlowPacket(first, ProtocolId.Unknown, Epoch, 60));
        _ = table.Ingest(new FlowPacket(new FlowKey(ProtocolId.Tcp, Client, 1001, Server, 80), ProtocolId.Unknown, Epoch.AddSeconds(1), 60));

        var key = Assert.Single(evicted);
        Assert.Equal(first.Canonicalize(), key);
        Assert.Equal(1, table.Count);
        Assert.Equal(1, table.EvictedCount);
    }

    [Fact]
    public void StreamTracker_DirectionOf_PicksNearestDirection()
    {
        var tracker = new TcpStreamTracker();
        _ = tracker.OnSegment(FlowDirection.Forward, Segment(1000, TcpFlags.Ack, "0123456789"));
        _ = tracker.OnSegment(FlowDirection.Reverse, Segment(5000, TcpFlags.Ack, "abcdefghij"));

        Assert.Equal(FlowDirection.Forward, tracker.DirectionOf(1005));
        Assert.Equal(FlowDirection.Reverse, tracker.DirectionOf(5005));
    }

    private static TcpSegment Segment(uint sequence, TcpFlags flags, string payload) =>
        new(sequence, 0, flags, 65535, Encoding.ASCII.GetBytes(payload), Epoch);

    private static ReadOnlyMemory<byte> UdpPayload(string text) => Encoding.ASCII.GetBytes(text);
}
