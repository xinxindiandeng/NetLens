namespace NetLens.Modules.Rules;

using System.Buffers.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// IPv4 修复器（Order=300，主文档 §13.4.2）：长度变化时更新 TotalLength 并重算首部校验和
/// （原校验和为 0 如 TSO 包时保持 0）；分片包变长产出 Blocker <c>MOD.IP_FRAGMENT_UNREPAIRABLE</c>。
/// </summary>
public sealed class Ipv4Repairer : IProtocolRepairer
{
    /// <inheritdoc />
    public string Id => "Ipv4Repairer";

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Ipv4;

    /// <inheritdoc />
    public int Order => 300;

    /// <inheritdoc />
    public bool CanRepair(in RepairContext ctx) =>
        ctx.IsChanged && FrameLayout.TryParse(ctx.MutableFrame, out var layout) && layout.IpVersion == 4;

    /// <inheritdoc />
    public RepairResult Repair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout) || layout.IpVersion != 4)
        {
            return RepairResult.Unchanged();
        }

        var frame = ctx.MutableFrame.ToArray();
        var delta = ctx.LengthDelta;
        if (delta != 0 && layout.IsIpFragment)
        {
            return RepairResult.Issue(
                ModificationIssueSeverity.Blocker,
                Id,
                "MOD.IP_FRAGMENT_UNREPAIRABLE",
                $"IPv4 分片包不可变长修改（Δ={delta}）。",
                "改用定长替换，或先重组分片后走应用平面。");
        }

        if (ctx.Options.RecalcNetworkLengths && delta != 0)
        {
            var totalLength = frame.Length - layout.IpOffset;
            if (totalLength > 65535)
            {
                return RepairResult.Issue(
                    ModificationIssueSeverity.Error,
                    Id,
                    "MOD.LENGTH_OVERFLOW",
                    $"IPv4 总长度 {totalLength} 超过上限 65535。",
                    "缩短载荷或走应用平面。");
            }

            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(layout.IpOffset + 2, 2), (ushort)totalLength);
        }

        if (ctx.Options.RecalcChecksums)
        {
            FrameChecksum.UpdateIpv4Header(frame, layout.IpOffset, layout.IpHeaderLength);
        }

        return frame.AsSpan().SequenceEqual(ctx.MutableFrame)
            ? RepairResult.Unchanged()
            : new RepairResult(frame, [], [Id]);
    }
}
