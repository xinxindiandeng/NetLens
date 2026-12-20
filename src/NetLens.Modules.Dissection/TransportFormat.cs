namespace NetLens.Modules.Dissection;

using System.Net;
using NetLens.Kernel.Models;

/// <summary>传输层解析器共用辅助：从父 IP 节点取地址、端口名等。</summary>
internal static class TransportFormat
{
    /// <summary>从父节点字段取源/目的 IP 地址；失败返回 <c>false</c>。</summary>
    public static bool TryGetAddresses(ProtocolNode? parent, out IPAddress src, out IPAddress dst)
    {
        src = IPAddress.None;
        dst = IPAddress.None;
        if (parent is null)
        {
            return false;
        }

        var srcText = parent.Field("ip.src")?.DisplayValue ?? parent.Field("ipv6.src")?.DisplayValue;
        var dstText = parent.Field("ip.dst")?.DisplayValue ?? parent.Field("ipv6.dst")?.DisplayValue;
        return IPAddress.TryParse(srcText, out src!) && IPAddress.TryParse(dstText, out dst!);
    }

    /// <summary>端口是否常见 HTTP 端口。</summary>
    public static bool IsHttpPort(int port) => port is 80 or 8000 or 8080 or 3128 or 8888;

    /// <summary>端口是否 DNS。</summary>
    public static bool IsDnsPort(int port) => port == 53;

    /// <summary>TCP 标志位文本。</summary>
    public static string FlagsText(byte flags)
    {
        var parts = new List<string>(4);
        if ((flags & 0x02) != 0)
        {
            parts.Add("SYN");
        }

        if ((flags & 0x10) != 0)
        {
            parts.Add("ACK");
        }

        if ((flags & 0x08) != 0)
        {
            parts.Add("PSH");
        }

        if ((flags & 0x01) != 0)
        {
            parts.Add("FIN");
        }

        if ((flags & 0x04) != 0)
        {
            parts.Add("RST");
        }

        if ((flags & 0x20) != 0)
        {
            parts.Add("URG");
        }

        return string.Join(", ", parts);
    }
}
