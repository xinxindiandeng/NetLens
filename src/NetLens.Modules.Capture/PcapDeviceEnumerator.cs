namespace NetLens.Modules.Capture;

using System.Net;
using System.Runtime.InteropServices;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>把 wpcap 设备列表转换为内核 <see cref="NetworkInterfaceInfo"/>（名称/描述编码兼容多语言）。</summary>
internal static class PcapDeviceEnumerator
{
    private const uint FlagLoopback = 0x00000001;
    private const uint FlagUp = 0x00000002;
    private const uint FlagRunning = 0x00000004;
    private const ushort AddressFamilyIPv4 = 2;
    private const ushort AddressFamilyIPv6 = 23;

    /// <summary>枚举当前可见接口；wpcap 不可用时返回空列表（原因由能力探测接口给出）。</summary>
    public static IReadOnlyList<NetworkInterfaceInfo> List()
    {
        if (!PcapNative.IsAvailable(out _))
        {
            return Array.Empty<NetworkInterfaceInfo>();
        }

        var errorBuffer = new byte[PcapNative.NativeErrorBufferSize];
        if (PcapNative.pcap_findalldevs(out var head, errorBuffer) != 0)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Network,
                "capture.live.enumerate_failed",
                $"枚举网络接口失败：{PcapNative.DecodeErrorBuffer(errorBuffer)}",
                Hint: "请确认 Npcap 服务（npcap）已启动，并以管理员身份重试。"));
        }

        try
        {
            var list = new List<NetworkInterfaceInfo>();
            for (var current = head; current != IntPtr.Zero;)
            {
                var device = Marshal.PtrToStructure<PcapNative.PcapIf>(current);
                var id = PcapNative.ReadNativeString(device.Name);
                if (!string.IsNullOrEmpty(id))
                {
                    var description = PcapNative.ReadNativeString(device.Description);
                    var isLoopback = (device.Flags & FlagLoopback) != 0;

                    // 旧 WinPcap 兼容层不填充 Flags（恒为 0）：此时按“启用”处理，避免误判为不可用接口。
                    var isUp = device.Flags == 0 || (device.Flags & (FlagUp | FlagRunning)) != 0;
                    var addresses = ReadAddresses(device.Addresses);
                    var name = string.IsNullOrWhiteSpace(description) ? id : description!;
                    list.Add(new NetworkInterfaceInfo(id, name, description, isLoopback, isUp, addresses));
                }

                current = device.Next;
            }

            return list;
        }
        finally
        {
            PcapNative.pcap_freealldevs(head);
        }
    }

    private static IReadOnlyList<string> ReadAddresses(IntPtr addressHead)
    {
        List<string>? addresses = null;
        for (var current = addressHead; current != IntPtr.Zero;)
        {
            var entry = Marshal.PtrToStructure<PcapNative.PcapAddr>(current);
            var text = FormatSockAddr(entry.Addr);
            if (text is not null)
            {
                (addresses ??= []).Add(text);
            }

            current = entry.Next;
        }

        return addresses ?? (IReadOnlyList<string>)Array.Empty<string>();
    }

    private static string? FormatSockAddr(IntPtr sockAddr)
    {
        if (sockAddr == IntPtr.Zero)
        {
            return null;
        }

        // Windows 套接字地址：AF_INET=2（地址在偏移 4，4 字节）；AF_INET6=23（地址在偏移 8，16 字节）。
        var family = (ushort)Marshal.ReadInt16(sockAddr);
        if (family == AddressFamilyIPv4)
        {
            var bytes = new byte[4];
            Marshal.Copy(sockAddr + 4, bytes, 0, 4);
            return new IPAddress(bytes).ToString();
        }

        if (family == AddressFamilyIPv6)
        {
            var bytes = new byte[16];
            Marshal.Copy(sockAddr + 8, bytes, 0, 16);
            return new IPAddress(bytes).ToString();
        }

        return null;
    }
}
