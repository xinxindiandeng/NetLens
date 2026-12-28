namespace NetLens.Services.Tests;

using System.Net;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using Xunit;

/// <summary>
/// 默认抓包网卡选择：装有虚拟网卡（VMware / VirtualBox）时不能按“首个可路由网卡”选卡，
/// 必须优先选持有默认网关的那块网卡，否则默认抓包一包不收。
/// </summary>
public sealed class PrimaryInterfaceSelectionTests
{
    private static readonly NetworkInterfaceInfo Vmnet = new(
        @"\Device\NPF_{VMNET}", "VMware Network Adapter VMnet8", null, IsLoopback: false, IsUp: true, Addresses: ["192.168.74.1"]);

    private static readonly NetworkInterfaceInfo Wifi = new(
        @"\Device\NPF_{WIFI}", "Intel(R) Wi-Fi 6E AX210", null, IsLoopback: false, IsUp: true, Addresses: ["192.168.0.10"]);

    private static readonly NetworkInterfaceInfo Loopback = new(
        @"\Device\NPF_{LOOP}", "Adapter for loopback traffic capture", null, IsLoopback: true, IsUp: true, Addresses: ["127.0.0.1"]);

    [Fact]
    public void SelectPrimary_优先选择持有默认网关的网卡()
    {
        var selected = PcapNetworkInterfaceProvider.SelectPrimary(
            [Vmnet, Loopback, Wifi],
            new HashSet<IPAddress> { IPAddress.Parse("192.168.0.10") });

        Assert.Equal(@"\Device\NPF_{WIFI}", selected);
    }

    [Fact]
    public void SelectPrimary_无网关信息时退回首个可路由网卡()
    {
        var selected = PcapNetworkInterfaceProvider.SelectPrimary([Vmnet, Loopback, Wifi], null);

        Assert.Equal(@"\Device\NPF_{VMNET}", selected);
    }

    [Fact]
    public void SelectPrimary_跳过环回与停用网卡()
    {
        var downWifi = Wifi with { IsUp = false };

        var selected = PcapNetworkInterfaceProvider.SelectPrimary(
            [Loopback, downWifi],
            new HashSet<IPAddress> { IPAddress.Parse("192.168.0.10") });

        Assert.Null(selected);
    }
}
