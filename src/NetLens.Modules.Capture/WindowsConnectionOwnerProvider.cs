namespace NetLens.Modules.Capture;

using System.Net;
using System.Runtime.InteropServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// Windows 系统连接表读取器：<c>GetExtendedTcpTable</c>（OWNER_PID）/ <c>GetExtendedUdpTable</c>（OWNER_PID），
/// 覆盖 IPv4 + IPv6，快照内部缓存（200ms TTL），失败时返回上次有效快照（不抛到抓包主链路）。
/// </summary>
/// <remarks>
/// 这是 Npcap 回退路径的用户态归属来源（主文档 §21.3：Npcap 无 PID，应用目标只能用户态后置解析）：
/// 仅用于“按应用抓包”过滤，不提供 WinDivert FLOW/SOCKET 的每包 Exact 归属。
/// </remarks>
public sealed class WindowsConnectionOwnerProvider : IConnectionOwnerProvider
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;
    private const int ErrorInsufficientBuffer = 122;
    private const int CacheTtlMs = 200;
    private const int InitialBufferBytes = 64 * 1024;

    private const int Tcp4RowSize = 24;
    private const int Tcp6RowSize = 56;
    private const int Udp4RowSize = 12;
    private const int Udp6RowSize = 28;

    private static readonly bool IsWindows = OperatingSystem.IsWindows();

    private readonly object _gate = new();
    private IReadOnlyList<ConnectionOwnerEntry> _cache = Array.Empty<ConnectionOwnerEntry>();
    private long _cacheAtMs = long.MinValue;

    /// <inheritdoc />
    public bool IsAvailable(out string? reason)
    {
        if (!IsWindows)
        {
            reason = "当前版本按应用归属仅支持 Windows（系统连接表 API）。";
            return false;
        }

        reason = null;
        return true;
    }

    /// <inheritdoc />
    public IReadOnlyList<ConnectionOwnerEntry> Snapshot(bool forceRefresh = false)
    {
        if (!IsWindows)
        {
            return Array.Empty<ConnectionOwnerEntry>();
        }

        var now = Environment.TickCount64;
        lock (_gate)
        {
            if (!forceRefresh && _cacheAtMs != long.MinValue && now - _cacheAtMs < CacheTtlMs)
            {
                return _cache;
            }

            try
            {
                var entries = new List<ConnectionOwnerEntry>(256);
                ReadTcp(entries);
                ReadUdp(entries);
                _cache = entries;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // 读取失败保留上次有效快照（首次失败为空表），不中断抓包。
            }

            _cacheAtMs = now;
            return _cache;
        }
    }

    private static void ReadTcp(List<ConnectionOwnerEntry> entries)
    {
        foreach (var family in new[] { AfInet, AfInet6 })
        {
            var buffer = ReadTable(family, udp: false);
            if (buffer == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                var count = Marshal.ReadInt32(buffer);
                var rowSize = family == AfInet ? Tcp4RowSize : Tcp6RowSize;
                for (var i = 0; i < count; i++)
                {
                    var row = IntPtr.Add(buffer, 4 + i * rowSize);
                    if (family == AfInet)
                    {
                        var local = ReadAddress(row, 4, 4);
                        var localPort = ReadPort(Marshal.ReadInt32(row, 8));
                        var remote = ReadAddress(row, 12, 4);
                        var remotePort = ReadPort(Marshal.ReadInt32(row, 16));
                        var pid = Marshal.ReadInt32(row, 20);
                        Add(entries, ProtocolId.Tcp, local, localPort, remote, remotePort, pid);
                    }
                    else
                    {
                        var local = ReadAddress(row, 0, 16);
                        var localPort = ReadPort(Marshal.ReadInt32(row, 20));
                        var remote = ReadAddress(row, 24, 16);
                        var remotePort = ReadPort(Marshal.ReadInt32(row, 44));
                        var pid = Marshal.ReadInt32(row, 52);
                        Add(entries, ProtocolId.Tcp, local, localPort, remote, remotePort, pid);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static void ReadUdp(List<ConnectionOwnerEntry> entries)
    {
        foreach (var family in new[] { AfInet, AfInet6 })
        {
            var buffer = ReadTable(family, udp: true);
            if (buffer == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                var count = Marshal.ReadInt32(buffer);
                var rowSize = family == AfInet ? Udp4RowSize : Udp6RowSize;
                for (var i = 0; i < count; i++)
                {
                    var row = IntPtr.Add(buffer, 4 + i * rowSize);
                    if (family == AfInet)
                    {
                        var local = ReadAddress(row, 0, 4);
                        var localPort = ReadPort(Marshal.ReadInt32(row, 4));
                        var pid = Marshal.ReadInt32(row, 8);
                        Add(entries, ProtocolId.Udp, local, localPort, IPAddress.Any, 0, pid);
                    }
                    else
                    {
                        var local = ReadAddress(row, 0, 16);
                        var localPort = ReadPort(Marshal.ReadInt32(row, 20));
                        var pid = Marshal.ReadInt32(row, 24);
                        Add(entries, ProtocolId.Udp, local, localPort, IPAddress.IPv6Any, 0, pid);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static void Add(List<ConnectionOwnerEntry> entries, ProtocolId transport, IPAddress local, int localPort, IPAddress remote, int remotePort, int pid)
    {
        if (pid > 0 && localPort > 0 && localPort <= 65535)
        {
            entries.Add(new ConnectionOwnerEntry(transport, local, localPort, remote, remotePort, pid));
        }
    }

    private static IntPtr ReadTable(int family, bool udp)
    {
        var size = InitialBufferBytes;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);
            var result = udp
                ? (int)GetExtendedUdpTable(buffer, ref size, false, family, UdpTableOwnerPid, 0)
                : (int)GetExtendedTcpTable(buffer, ref size, false, family, TcpTableOwnerPidAll, 0);
            if (result == 0)
            {
                return buffer;
            }

            Marshal.FreeHGlobal(buffer);
            if (result != ErrorInsufficientBuffer)
            {
                return IntPtr.Zero;
            }
        }

        return IntPtr.Zero;
    }

    private static IPAddress ReadAddress(IntPtr row, int offset, int length)
    {
        var bytes = new byte[length];
        Marshal.Copy(IntPtr.Add(row, offset), bytes, 0, length);
        return new IPAddress(bytes);
    }

    private static int ReadPort(int raw)
    {
        var low = raw & 0xFFFF;
        return ((low & 0xFF) << 8) | ((low >> 8) & 0xFF);
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, [MarshalAs(UnmanagedType.Bool)] bool bOrder, int ulAf, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetExtendedUdpTable(IntPtr pUdpTable, ref int pdwSize, [MarshalAs(UnmanagedType.Bool)] bool bOrder, int ulAf, int tableClass, uint reserved);
}
