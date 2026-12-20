namespace NetLens.Modules.Capture;

using System.Net;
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
    public string? DetectPrimaryInterface()
    {
        var devices = PcapDeviceEnumerator.List();
        NetworkInterfaceInfo? fallback = null;
        foreach (var device in devices)
        {
            if (!device.IsUp || device.IsLoopback)
            {
                continue;
            }

            fallback ??= device;
            if (device.SafeAddresses.Any(IsRoutableIPv4))
            {
                return device.Id;
            }
        }

        return fallback?.Id;
    }

    private static bool IsRoutableIPv4(string text) =>
        IPAddress.TryParse(text, out var address) &&
        address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
        !IPAddress.IsLoopback(address) &&
        !text.StartsWith("169.254.", StringComparison.Ordinal);
}
