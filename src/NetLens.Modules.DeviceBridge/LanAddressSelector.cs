namespace NetLens.Modules.DeviceBridge;

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetLens.Kernel.Models;

/// <summary>局域网端点选择器（M11）：把可选主机地址与端口解析为手机可访问的端点列表。</summary>
public static class LanAddressSelector
{
    /// <summary>默认证书门户 / 配对页面端口。</summary>
    public const int DefaultPortalPort = 17325;

    /// <summary>枚举本机可用局域网 IPv4 地址（排除回环与未启用接口），按接口名与地址排序。</summary>
    public static IReadOnlyList<string> DiscoverLocalAddresses()
    {
        var addresses = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(unicast.Address))
                    {
                        continue;
                    }

                    var text = unicast.Address.ToString();
                    if (!addresses.Contains(text, StringComparer.Ordinal))
                    {
                        addresses.Add(text);
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
            // 探测失败时回退到空列表（调用方会得到 127.0.0.1 本机端点，不阻塞配对流程）。
        }

        addresses.Sort(StringComparer.Ordinal);
        return addresses;
    }

    /// <summary>
    /// 根据配对选项生成端点：显式主机地址优先，否则自动发现；端口按 VPN 隧道 / 代理 / 门户场景选择。
    /// 无可用主机地址时回退为 <c>127.0.0.1</c>（仅本机可达），不抛异常。
    /// </summary>
    /// <param name="options">配对选项（可空）。</param>
    /// <param name="portalPort">默认门户端口。</param>
    public static IReadOnlyList<LanEndpoint> Select(PairingOfferOptions? options, int portalPort = DefaultPortalPort)
    {
        IReadOnlyList<string> hosts = options?.HostAddresses is { Count: > 0 } explicitHosts
            ? [.. explicitHosts.Where(host => !string.IsNullOrWhiteSpace(host)).Select(host => host.Trim()).Distinct(StringComparer.Ordinal).OrderBy(host => host, StringComparer.Ordinal)]
            : DiscoverLocalAddresses();

        if (hosts.Count == 0)
        {
            hosts = ["127.0.0.1"];
        }

        var port = options?.ForVpnTunnel == true
            ? options.TunnelPort ?? portalPort
            : options?.ForWebConsole == true
                ? portalPort
                : options?.ProxyPort ?? portalPort;

        var interfaceName = options?.ForVpnTunnel == true ? "tunnel" : options?.ProxyPort is not null ? "proxy" : "portal";
        return [.. hosts.Select(host => new LanEndpoint(host, port, interfaceName))];
    }
}
