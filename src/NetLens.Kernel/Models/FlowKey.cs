namespace NetLens.Kernel.Models;

using System.Net;
using NetLens.Kernel.Primitives;

/// <summary>流键（传输层 5 元组 + 接口/VLAN）。</summary>
public readonly record struct FlowKey(
    ProtocolId Transport,
    IPAddress Src,
    int SrcPort,
    IPAddress Dst,
    int DstPort,
    int InterfaceId = 0,
    int VlanId = 0,
    bool Bidirectional = true)
{
    /// <summary>返回反向键（双向流下与 <see cref="Canonicalize"/> 等价）。</summary>
    public FlowKey Reverse() =>
        new(Transport, Dst, DstPort, Src, SrcPort, InterfaceId, VlanId, Bidirectional);

    /// <summary>返回规范方向键：端点按（地址字节序、端口）排序，保证正反方向落到同一键。</summary>
    public FlowKey Canonicalize()
    {
        if (!Bidirectional)
        {
            return this;
        }

        var compare = CompareEndpoint(Src, SrcPort, Dst, DstPort);
        return compare <= 0 ? this : Reverse();
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var name = Transport switch
        {
            ProtocolId.Tcp => "tcp",
            ProtocolId.Udp => "udp",
            ProtocolId.Sctp => "sctp",
            _ => Transport.ToString().ToLowerInvariant(),
        };
        return $"{name} {new Endpoint(Src, SrcPort)} -> {new Endpoint(Dst, DstPort)}";
    }

    private static int CompareEndpoint(IPAddress leftAddress, int leftPort, IPAddress rightAddress, int rightPort)
    {
        var left = leftAddress.GetAddressBytes();
        var right = rightAddress.GetAddressBytes();
        var length = Math.Min(left.Length, right.Length);
        for (var i = 0; i < length; i++)
        {
            var diff = left[i].CompareTo(right[i]);
            if (diff != 0)
            {
                return diff;
            }
        }

        var lengthDiff = left.Length.CompareTo(right.Length);
        return lengthDiff != 0 ? lengthDiff : leftPort.CompareTo(rightPort);
    }
}
