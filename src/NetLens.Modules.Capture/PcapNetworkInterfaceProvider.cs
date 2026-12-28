namespace NetLens.Modules.Capture;

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>基于 wpcap 设备列表的网络接口提供器（Wire 层只做枚举与首选探测，不持有抓包句柄）。</summary>
public sealed class PcapNetworkInterfaceProvider : INetworkInterfaceProvider
{
    /// <inheritdoc />
    public bool IsAvailable(out string? reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            reason = "当前版本实时抓包仅支持 Windows（需用户自装 Npcap）；其他系统请使用离线文件导入。";
            return false;
        }

        return PcapNative.IsAvailable(out reason);
    }

    /// <inheritdoc />
    public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces() => PcapDeviceEnumerator.List();

    /// <inheritdoc />
    public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId)
    {
        if (string.IsNullOrWhiteSpace(ifaceId))
        {
            return Array.Empty<IPAddress>();
        }

        foreach (var device in PcapDeviceEnumerator.List())
        {
            if (!string.Equals(device.Id, ifaceId, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(device.Name, ifaceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var addresses = new List<IPAddress>();
            foreach (var text in device.SafeAddresses)
            {
                if (IPAddress.TryParse(text, out var address))
                {
                    addresses.Add(address);
                }
            }

            return addresses;
        }

        return Array.Empty<IPAddress>();
    }

    /// <inheritdoc />
    public string? DetectPrimaryInterface() => SelectPrimary(PcapDeviceEnumerator.List(), DefaultRouteAddresses());

    /// <summary>
    /// 首选网卡判定：优先“持有默认网关的网卡”，其次首个带可路由 IPv4 的网卡，最后首个启用网卡。
    /// VMware / VirtualBox / Hyper-V 虚拟网卡同样带可路由地址，只按地址判定会在装有虚拟网卡时误选，导致默认抓包一包不收。
    /// </summary>
    /// <param name="devices">Npcap 设备列表。</param>
    /// <param name="defaultRouteAddresses">本机持有默认网关的网卡 IPv4 地址集合（空集时退化为首个可路由网卡）。</param>
    internal static string? SelectPrimary(IReadOnlyList<NetworkInterfaceInfo> devices, IReadOnlySet<IPAddress>? defaultRouteAddresses)
    {
        NetworkInterfaceInfo? fallback = null;
        NetworkInterfaceInfo? routable = null;
        foreach (var device in devices)
        {
            if (!device.IsUp || device.IsLoopback)
            {
                continue;
            }

            fallback ??= device;
            var routableAddresses = device.SafeAddresses.Where(IsRoutableIPv4).ToList();
            if (routableAddresses.Count == 0)
            {
                continue;
            }

            routable ??= device;
            if (defaultRouteAddresses is not null &&
                routableAddresses.Any(text => IPAddress.TryParse(text, out var address) && defaultRouteAddresses.Contains(address)))
            {
                return device.Id;
            }
        }

        return (routable ?? fallback)?.Id;
    }

    /// <summary>本机持有默认网关的在用网卡上的 IPv4 地址（读取失败返回空集，判定退化为“首个可路由网卡”）。</summary>
    private static HashSet<IPAddress> DefaultRouteAddresses()
    {
        var addresses = new HashSet<IPAddress>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                var properties = nic.GetIPProperties();
                var hasGateway = properties.GatewayAddresses.Any(gateway =>
                    gateway.Address is { } address && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any));
                if (!hasGateway)
                {
                    continue;
                }

                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        addresses.Add(unicast.Address);
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
            // 网关信息读取失败：保留空集，由调用方退化选卡。
        }

        return addresses;
    }

    private static bool IsRoutableIPv4(string text) =>
        IPAddress.TryParse(text, out var address) &&
        address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
        !IPAddress.IsLoopback(address) &&
        !text.StartsWith("169.254.", StringComparison.Ordinal);
}
