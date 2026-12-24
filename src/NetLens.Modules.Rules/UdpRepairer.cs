namespace NetLens.Modules.Rules;

using System.Buffers.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// UDP 修复器（Order=200，主文档 §13.4.2）：长度变化时更新 UDP Length 并重算校验和（原校验和为 0 保持 0，
/// IPv6 除外）；超出 UDP 长度上限（65535）产出 Blocker <c>MOD.LENGTH_OVERFLOW</c>。
/// </summary>
public sealed class UdpRepairer : IProtocolRepairer
{
    /// <inheritdoc />
    public string Id => "UdpRepairer";

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Udp;

    /// <inheritdoc />
    public int Order => 200;

    /// <inheritdoc />
    public bool CanRepair(in RepairContext ctx) =>
        ctx.IsChanged && FrameLayout.TryParse(ctx.MutableFrame, out var layout) && layout.IsUdp;

    /// <inheritdoc />
    public RepairResult Repair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout) || !layout.IsUdp)
        {
            return RepairResult.Unchanged();
        }

        var frame = ctx.MutableFrame.ToArray();
        var delta = ctx.LengthDelta;
        if (delta != 0)
        {
            var length = frame.Length - layout.TransportOffset;
            if (length > 65535)
            {
                return RepairResult.Issue(
                    ModificationIssueSeverity.Blocker,
                    Id,
                    "MOD.LENGTH_OVERFLOW",
                    $"UDP 长度 {length} 超过上限 65535。",
                    "缩短载荷或走应用平面。");
            }

            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(layout.TransportOffset + 4, 2), (ushort)length);
        }

        if (ctx.Options.RecalcChecksums)
        {
            var original = BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(layout.TransportOffset + 6, 2));
            if (original != 0 || layout.IpVersion == 6)
            {
                FrameChecksum.WriteTransportChecksum(frame, layout, 6, zeroResultAsAllOnes: true);
            }
        }

        return frame.AsSpan().SequenceEqual(ctx.MutableFrame)
            ? RepairResult.Unchanged()
            : new RepairResult(frame, [], [Id]);
    }
}
