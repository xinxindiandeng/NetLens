namespace NetLens.Modules.Rules;

using System.Buffers.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// IPv6 修复器（Order=300，主文档 §13.4.2）：长度变化时更新 PayloadLength（不含扩展头校验和）；
/// 含分片扩展头的包变长产出 Blocker <c>MOD.IP_FRAGMENT_UNREPAIRABLE</c>。
/// </summary>
public sealed class Ipv6Repairer : IProtocolRepairer
{
    /// <inheritdoc />
    public string Id => "Ipv6Repairer";

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Ipv6;

    /// <inheritdoc />
    public int Order => 300;

    /// <inheritdoc />
    public bool CanRepair(in RepairContext ctx) =>
        ctx.IsChanged && FrameLayout.TryParse(ctx.MutableFrame, out var layout) && layout.IpVersion == 6;

    /// <inheritdoc />
    public RepairResult Repair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout) || layout.IpVersion != 6)
        {
            return RepairResult.Unchanged();
        }

        var frame = ctx.MutableFrame.ToArray();
        var delta = ctx.LengthDelta;
        if (delta != 0 && layout.IsIpv6Fragment)
        {
            return RepairResult.Issue(
                ModificationIssueSeverity.Blocker,
                Id,
                "MOD.IP_FRAGMENT_UNREPAIRABLE",
                $"IPv6 分片包不可变长修改（Δ={delta}）。",
                "改用定长替换，或先重组分片后走应用平面。");
        }

        if (ctx.Options.RecalcNetworkLengths && delta != 0)
        {
            var payloadLength = frame.Length - layout.IpOffset - 40;
            if (payloadLength > 65535)
            {
                return RepairResult.Issue(
                    ModificationIssueSeverity.Error,
                    Id,
                    "MOD.LENGTH_OVERFLOW",
                    $"IPv6 PayloadLength {payloadLength} 超过上限 65535。",
                    "缩短载荷或走应用平面。");
            }

            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(layout.IpOffset + 4, 2), (ushort)payloadLength);
        }

        return frame.AsSpan().SequenceEqual(ctx.MutableFrame)
            ? RepairResult.Unchanged()
            : new RepairResult(frame, [], [Id]);
    }
}
