namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>从传输层协议节点与帧字节提取重组所需负载（TCP 段 / UDP 负载），供处理管线与追踪流共用。</summary>
public static class TransportPayload
{
    /// <summary>从 TCP 节点提取序号/确认号/标志/窗口与负载；字段缺失或偏移越界返回 <c>false</c>。</summary>
    public static bool TryReadTcpSegment(ProtocolNode tcp, ReadOnlyMemory<byte> frame, DateTimeOffset timestamp, out TcpSegment segment)
    {
        ArgumentNullException.ThrowIfNull(tcp);
        segment = default;
        if (tcp.Field("tcp.seq")?.Value is not uint sequence || tcp.Field("tcp.flags")?.Value is not byte flags)
        {
            return false;
        }

        var acknowledgment = tcp.Field("tcp.ack")?.Value is uint ack ? ack : 0u;
        var window = tcp.Field("tcp.window_size")?.Value is int size ? size : 0;
        var start = tcp.Offset + tcp.Length;
        if (start > frame.Length)
        {
            return false;
        }

        var available = frame.Length - start;
        var declared = tcp.Field("tcp.len")?.Value is int length ? length : available;
        var payload = frame.Slice(start, Math.Min(available, Math.Max(0, declared)));
        segment = new TcpSegment(sequence, acknowledgment, (TcpFlags)flags, window, payload, timestamp);
        return true;
    }

    /// <summary>从 UDP 节点提取负载（按 udp.length 截断并去除首部）。</summary>
    public static ReadOnlyMemory<byte> ReadUdpPayload(ProtocolNode udp, ReadOnlyMemory<byte> frame)
    {
        ArgumentNullException.ThrowIfNull(udp);
        var start = udp.Offset + udp.Length;
        if (start >= frame.Length)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        var available = frame.Length - start;
        var declared = udp.Field("udp.length")?.Value is int length && length >= 8 ? length - 8 : available;
        return frame.Slice(start, Math.Min(available, declared));
    }
}
