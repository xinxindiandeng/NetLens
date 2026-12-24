namespace NetLens.Modules.Rules;

using System.Buffers.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// TCP 修复器（Order=200，主文档 §13.4.2）：载荷变化后重算 TCP 校验和（伪首部）；
/// <see cref="FixSequence"/>=true 且长度变化时把 (seq, Δ) 登记到 <see cref="SequenceAdjustmentTable"/> 并修正本包 ack，
/// 缺少流键/补偿表或无法定位区间时产出 Error <c>MOD.TCP_SEQ_UNREPAIRABLE</c>（fail-closed），表溢出产出
/// Blocker <c>MOD.SEQ_TABLE_OVERFLOW</c>。
/// </summary>
public sealed class TcpRepairer : IProtocolRepairer
{
    private readonly SequenceAdjustmentTable? _sequences;

    /// <summary>构造 TCP 修复器。</summary>
    /// <param name="sequences">TCP 序号补偿表（可空；为空时变长改包会 fail-closed）。</param>
    /// <param name="fixChecksum">是否重算 TCP 校验和（默认 true）。</param>
    /// <param name="fixSequence">是否修复 TCP 序号补偿（默认 true）。</param>
    public TcpRepairer(SequenceAdjustmentTable? sequences = null, bool fixChecksum = true, bool fixSequence = true)
    {
        _sequences = sequences;
        FixChecksum = fixChecksum;
        FixSequence = fixSequence;
    }

    /// <inheritdoc />
    public string Id => "TcpRepairer";

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Tcp;

    /// <inheritdoc />
    public int Order => 200;

    /// <summary>是否重算校验和。</summary>
    public bool FixChecksum { get; }

    /// <summary>是否修复 TCP 序号补偿。</summary>
    public bool FixSequence { get; }

    /// <inheritdoc />
    public bool CanRepair(in RepairContext ctx) =>
        ctx.IsChanged && FrameLayout.TryParse(ctx.MutableFrame, out var layout) && layout.IsTcp;

    /// <inheritdoc />
    public RepairResult Repair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout) || !layout.IsTcp)
        {
            return RepairResult.Unchanged();
        }

        var frame = ctx.MutableFrame.ToArray();
        var applied = false;
        var delta = ctx.LengthDelta;

        if (FixSequence && delta != 0)
        {
            if (_sequences is null || ctx.FlowKey is not { } flowKey)
            {
                return RepairResult.Issue(
                    ModificationIssueSeverity.Error,
                    Id,
                    "MOD.TCP_SEQ_UNREPAIRABLE",
                    $"TCP 变长改包缺少流键或序号补偿表（Δ={delta}），无法补偿后续序号。",
                    "改用定长替换，或走应用平面代理改包。");
            }

            var sequence = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(layout.TransportOffset + 4, 4));
            if (!_sequences.Record(flowKey, ctx.Direction, sequence, delta, ctx.At))
            {
                return RepairResult.Issue(
                    ModificationIssueSeverity.Blocker,
                    Id,
                    "MOD.SEQ_TABLE_OVERFLOW",
                    "TCP 序号补偿表溢出，已拒绝本次变长改包。",
                    "改用定长替换，或重置该流补偿表后重试。");
            }

            applied = true;

            var acknowledgment = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(layout.TransportOffset + 8, 4));
            if (acknowledgment != 0)
            {
                var patch = _sequences.Patch(flowKey, ctx.Direction, sequence, acknowledgment, ctx.At);
                if (patch is null)
                {
                    return RepairResult.Issue(
                        ModificationIssueSeverity.Error,
                        Id,
                        "MOD.TCP_SEQ_UNREPAIRABLE",
                        "TCP 序号补偿无法定位区间（跨越缺口），已拒绝本次改包。",
                        "改用定长替换，或走应用平面代理改包。");
                }

                if (patch.Value.Acknowledgment is { } newAck && newAck != acknowledgment)
                {
                    BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(layout.TransportOffset + 8, 4), newAck);
                }
            }
        }

        if (FixChecksum && ctx.Options.RecalcChecksums)
        {
            var before = BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(layout.TransportOffset + 16, 2));
            FrameChecksum.WriteTransportChecksum(frame, layout, 16, zeroResultAsAllOnes: false);
            var after = BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(layout.TransportOffset + 16, 2));
            if (before != after)
            {
                applied = true;
            }
        }

        if (!applied)
        {
            return RepairResult.Unchanged();
        }

        return new RepairResult(frame, [], [Id]);
    }
}
