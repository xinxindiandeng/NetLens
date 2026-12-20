namespace NetLens.Modules.Capture;

using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// wpcap（Npcap / WinPcap 兼容层）P/Invoke 绑定与动态库加载解析。
/// </summary>
/// <remarks>
/// 不引入 SharpPcap 等第三方封装：只用 BCL 的 <see cref="NativeLibrary"/> 与 <see cref="DllImportAttribute"/> 直接调用
/// 用户自行安装的 Npcap（永不随包分发，遵守许可证底线）。加载顺序为
/// <c>%SystemRoot%\System32\Npcap\wpcap.dll</c> → <c>%SystemRoot%\System32\wpcap.dll</c> → 默认搜索路径，
/// 可用性探测结果与原因缓存到静态字段，避免每次枚举都重复探测。
/// </remarks>
internal static class PcapNative
{
    private const string LibraryName = "wpcap.dll";

    /// <summary>PCAP_ERRBUF_SIZE：wpcap 错误缓冲固定长度（256 字节）。</summary>
    internal const int NativeErrorBufferSize = 256;

    private static readonly object Gate = new();
    private static bool _resolverRegistered;
    private static IntPtr _libraryHandle;
    private static string? _unavailableReason;

    static PcapNative() => EnsureLoaded();

    /// <summary>是否已成功加载 wpcap 动态库。</summary>
    public static bool IsLoaded => _libraryHandle != IntPtr.Zero;

    /// <summary>能力探测：未加载时返回 <c>false</c> 并给出面向用户的原因。</summary>
    public static bool IsAvailable(out string? reason)
    {
        EnsureLoaded();
        reason = _unavailableReason;
        return _libraryHandle != IntPtr.Zero;
    }

    /// <summary>读取 wpcap 版本字符串（探测失败返回空字符串，不抛异常）。</summary>
    public static string GetLibraryVersion()
    {
        if (!IsLoaded)
        {
            return string.Empty;
        }

        try
        {
            var pointer = pcap_lib_version();
            return ReadNativeString(pointer) ?? string.Empty;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException)
        {
            return string.Empty;
        }
    }

    /// <summary>读取以 NUL 结尾的本地字符串：先按严格 UTF-8 解码，失败再按 Windows ANSI 代码页（CP_ACP）解码。</summary>
    public static string? ReadNativeString(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        var length = 0;
        while (Marshal.ReadByte(pointer, length) != 0)
        {
            length++;
        }

        if (length == 0)
        {
            return string.Empty;
        }

        var bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return DecodeNativeBytes(bytes);
    }

    /// <summary>解码驱动返回的字节串：合法 UTF-8 直接使用，否则在 Windows 上回退 ANSI 代码页（避免中文网卡名乱码）。</summary>
    internal static string DecodeNativeBytes(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // 非 UTF-8（旧驱动/兼容层返回 ANSI），走系统代码页转换。
        }

        if (OperatingSystem.IsWindows())
        {
            var converted = AnsiToUnicode(bytes);
            if (converted is not null)
            {
                return converted;
            }
        }

        return Encoding.Latin1.GetString(bytes);
    }

    /// <summary>把驱动写入的定长错误缓冲（NUL 结尾）转换为可读文本。</summary>
    public static string DecodeErrorBuffer(byte[] buffer)
    {
        if (buffer is null || buffer.Length == 0)
        {
            return string.Empty;
        }

        var length = Array.IndexOf(buffer, (byte)0);
        if (length < 0)
        {
            length = buffer.Length;
        }

        return length == 0 ? string.Empty : DecodeNativeBytes(buffer.AsSpan(0, length).ToArray());
    }

    private static void EnsureLoaded()
    {
        if (_libraryHandle != IntPtr.Zero)
        {
            return;
        }

        lock (Gate)
        {
            if (_libraryHandle != IntPtr.Zero || _unavailableReason is not null)
            {
                return;
            }

            if (!_resolverRegistered)
            {
                try
                {
                    NativeLibrary.SetDllImportResolver(typeof(PcapNative).Assembly, ResolveLibrary);
                }
                catch (InvalidOperationException)
                {
                    // 程序集已注册过解析器：忽略并退回默认查找规则。
                }

                _resolverRegistered = true;
            }

            if (!OperatingSystem.IsWindows())
            {
                _unavailableReason = "当前版本实时抓包仅支持 Windows（需用户自装 Npcap）；其他系统请使用离线文件导入。";
                return;
            }

            foreach (var candidate in CandidatePaths())
            {
                if (NativeLibrary.TryLoad(candidate, out var handle))
                {
                    _libraryHandle = handle;
                    return;
                }
            }

            _unavailableReason = "未检测到 Npcap（wpcap.dll）。请安装 Npcap（勾选 WinPcap API 兼容模式），或改用离线文件导入。";
        }
    }

    private static IEnumerable<string> CandidatePaths()
    {
        var systemDirectory = Environment.SystemDirectory;
        if (!string.IsNullOrEmpty(systemDirectory))
        {
            // Npcap 1.x 的默认安装位置优先于 System32 下的 WinPcap 兼容副本。
            yield return Path.Combine(systemDirectory, "Npcap", LibraryName);
            yield return Path.Combine(systemDirectory, LibraryName);
        }

        yield return LibraryName;
    }

    private static IntPtr ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        EnsureLoaded();
        return _libraryHandle;
    }

    private static string? AnsiToUnicode(byte[] bytes)
    {
        try
        {
            var required = MultiByteToWideChar(0, 0, bytes, bytes.Length, null, 0);
            if (required <= 0)
            {
                return null;
            }

            var buffer = new char[required];
            var written = MultiByteToWideChar(0, 0, bytes, bytes.Length, buffer, buffer.Length);
            return written > 0 ? new string(buffer, 0, written) : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    // ---------------- 结构体（仅用于字段布局，不直接作为 out 结构体封送） ----------------

    [StructLayout(LayoutKind.Sequential)]
    internal struct PcapIf
    {
        public IntPtr Next;
        public IntPtr Name;
        public IntPtr Description;
        public IntPtr Addresses;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PcapAddr
    {
        public IntPtr Next;
        public IntPtr Addr;
        public IntPtr Netmask;
        public IntPtr Broadaddr;
        public IntPtr Dstaddr;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BpfProgram
    {
        public uint Length;
        public IntPtr Instructions;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PcapStat
    {
        public uint Received;
        public uint Dropped;
        public uint InterfaceDropped;
    }

    // ---------------- 设备枚举与打开 / 配置 / 读取 ----------------

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_findalldevs(out IntPtr alldevs, [In, Out] byte[] errbuf);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void pcap_freealldevs(IntPtr alldevs);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    internal static extern IntPtr pcap_create([MarshalAs(UnmanagedType.LPUTF8Str)] string source, [In, Out] byte[] errbuf);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_set_snaplen(IntPtr p, int snaplen);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_set_promisc(IntPtr p, int promisc);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_set_timeout(IntPtr p, int readTimeoutMilliseconds);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_set_buffer_size(IntPtr p, int bufferSizeBytes);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_set_immediate_mode(IntPtr p, int immediate);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_activate(IntPtr p);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_datalink(IntPtr p);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    internal static extern int pcap_compile(IntPtr p, ref BpfProgram program, [MarshalAs(UnmanagedType.LPUTF8Str)] string filter, int optimize, uint netmask);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_setfilter(IntPtr p, ref BpfProgram program);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void pcap_freecode(ref BpfProgram program);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_next_ex(IntPtr p, out IntPtr packetHeader, out IntPtr packetData);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr pcap_geterr(IntPtr p);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr pcap_statustostr(int status);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern IntPtr pcap_lib_version();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int pcap_stats(IntPtr p, out PcapStat stats);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void pcap_close(IntPtr p);

    [DllImport("kernel32.dll", EntryPoint = "MultiByteToWideChar", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MultiByteToWideChar(uint codePage, uint flags, byte[] multiByteStr, int multiByteCount, [Out] char[]? wideCharStr, int wideCharCount);
}
