namespace NetLens.Modules.Rules;

using System.Buffers.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 同连接后续包的 TCP 序号补偿入口（主文档 §13.4.3）：按 <see cref="SequenceAdjustmentTable.Patch"/>
/// 修正同方向后续包的 seq，并按反向表修正 ack，最后重算 TCP 校验和；
/// 无法定位区间（跨越缺口）时 fail-closed 保持原帧并返回 <see cref="SequenceCompensationStatus.Failed"/>。
/// </summary>
public sealed class TcpSequenceCompensator
{
    private readonly SequenceAdjustmentTable _table;
    private readonly IClock _clock;

    /// <summary>构造 TCP 序号补偿器。</summary>
    /// <param name="table">TCP 序号补偿表。</param>
    /// <param name="clock">时钟（可空；未显式传入时刻时用于补偿表 TTL 清理）。</param>
    public TcpSequenceCompensator(SequenceAdjustmentTable table, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        _table = table;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>使用的序号补偿表。</summary>
    public SequenceAdjustmentTable Table => _table;

    /// <summary>对同连接后续包应用序号/确认号补偿。</summary>
    /// <param name="packet">后续包视图（需含流键与方向）。</param>
    /// <param name="at">补偿时刻（可空；默认取时钟当前时间）。</param>
    public SequenceCompensationResult Compensate(RawPacketView packet, DateTimeOffset? at = null)
    {
        var frame = packet.Frame.Span;
        if (packet.FlowKey is not { } flowKey || !FrameLayout.TryParse(frame, out var layout) || !layout.IsTcp)
        {
            return new SequenceCompensationResult(SequenceCompensationStatus.NotApplicable, packet.Frame, null, "非 TCP 帧或缺少流键");
        }

        var tcp = layout.TransportOffset;
        var sequence = BinaryPrimitives.ReadUInt32BigEndian(frame[(tcp + 4)..]);
        var acknowledgment = BinaryPrimitives.ReadUInt32BigEndian(frame[(tcp + 8)..]);
        var patch = _table.Patch(
            flowKey,
            packet.Direction,
            sequence,
            acknowledgment == 0 ? null : acknowledgment,
            at ?? _clock.UtcNow);
        if (patch is null)
        {
            return new SequenceCompensationResult(
                SequenceCompensationStatus.Failed,
                packet.Frame,
                null,
                "TCP 序号补偿无法定位区间（跨越缺口），已保持原帧。");
        }

        var value = patch.Value;
        var ackChanged = value.Acknowledgment is { } newAck && newAck != acknowledgment;
        if (value.Sequence == sequence && !ackChanged)
        {
            return new SequenceCompensationResult(SequenceCompensationStatus.Unchanged, packet.Frame, value);
        }

        var copy = frame.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(tcp + 4, 4), value.Sequence);
        if (ackChanged)
        {
            BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(tcp + 8, 4), value.Acknowledgment!.Value);
        }

        FrameChecksum.WriteTransportChecksum(copy, layout, 16, zeroResultAsAllOnes: false);
        return new SequenceCompensationResult(SequenceCompensationStatus.Compensated, copy, value);
    }
}
