namespace NetLens.Modules.Capture;

using System.Runtime.InteropServices;

/// <summary>
/// ETW 用户态实时会话的最小 Win32 互操作布局（仅 64 位进程）。
/// 结构字节布局逐一对照 Windows SDK <c>evntrace.h</c>（Microsoft Learn：EVENT_TRACE_HEADER /
/// EVENT_TRACE / EVENT_TRACE_LOGFILEW / EVENT_TRACE_PROPERTIES），并用显式偏移锁定，避免不同运行时的默认封送差异。
/// </summary>
/// <remarks>
/// 仅被 <see cref="WindowsEtwNetworkOwnerSource"/> 使用；所有结构尺寸都有单测断言（x64：48 / 88 / 120 / 280 / 448）。
/// 若未来支持 x86，需按 x86 布局另建常量（当前在 Start 中直接以“仅支持 64 位”降级）。
/// </remarks>
internal static class EtwNative
{
    /// <summary>NT Kernel Logger 会话名（系统唯一内核日志会话）。</summary>
    public const string KernelLoggerName = "NT Kernel Logger";

    /// <summary>ETW 停止会话控制码（EVENT_TRACE_CONTROL_STOP）。</summary>
    public const int EventTraceControlStop = 1;

    /// <summary>WNode 标志：按 GUID 跟踪（WNODE_FLAG_TRACED_GUID）。</summary>
    public const uint WnodeFlagTracedGuid = 0x00020000;

    /// <summary>实时投递模式（EVENT_TRACE_REAL_TIME_MODE / PROCESS_TRACE_MODE_REAL_TIME）。</summary>
    public const uint RealTimeMode = 0x00000100;

    /// <summary>启用 TCP/IP 内核事件（EVENT_TRACE_FLAG_NETWORK_TCPIP = 0x00010000）。</summary>
    public const uint EnableNetworkTcpIp = 0x00010000;

    /// <summary>EVENT_TRACE_PROPERTIES 固定部分长度（x64）。</summary>
    public const int PropertiesSize = 120;

    /// <summary>会话属性缓冲区总长度：属性 + 会话名（UTF-16）+ 余量（对齐 SDK 示例的 1024）。</summary>
    public const int PropertiesBufferBytes = 1024;

    /// <summary>WIN32 错误码：会话已存在。</summary>
    public const int ErrorAlreadyExists = 183;

    /// <summary>WIN32 错误码：拒绝访问（权限不足）。</summary>
    public const int ErrorAccessDenied = 5;

    /// <summary>系统跟踪控制 GUID（SystemTraceControlGuid：9e814aad-3204-11d2-9a82-006008a86939），NT Kernel Logger 会话使用。</summary>
    public static readonly Guid SystemTraceControlGuid = new("9e814aad-3204-11d2-9a82-006008a86939");

    /// <summary>TcpIp 内核事件类别 GUID（9a280ac0-c8e0-11d1-84e2-00c04fb998a2）。</summary>
    public static readonly Guid TcpIpGuid = new("9a280ac0-c8e0-11d1-84e2-00c04fb998a2");

    /// <summary>创建并启动跟踪会话；返回 WIN32 错误码（0 成功）。</summary>
    [DllImport("advapi32.dll", EntryPoint = "StartTraceW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int StartTraceW(out long sessionHandle, string sessionName, IntPtr properties);

    /// <summary>查询/停止/更新跟踪会话；返回 WIN32 错误码（0 成功）。</summary>
    [DllImport("advapi32.dll", EntryPoint = "ControlTraceW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int ControlTraceW(long sessionHandle, string? sessionName, IntPtr properties, int controlCode);

    /// <summary>打开跟踪会话/文件用于消费；成功返回 TRACEHANDLE（失败为 -1）。</summary>
    [DllImport("advapi32.dll", EntryPoint = "OpenTraceW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern long OpenTraceW(ref EventTraceLogfileW logfile);

    /// <summary>开始消费事件（阻塞直至会话停止）；返回 WIN32 错误码。</summary>
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern int ProcessTrace([In] long[] handleArray, int handleCount, IntPtr startTime, IntPtr endTime);

    /// <summary>关闭 OpenTrace 返回的句柄（会促使 ProcessTrace 返回）。</summary>
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern int CloseTrace(long traceHandle);

    /// <summary>经典事件回调（PEVENT_CALLBACK）：参数为 EVENT_TRACE*。</summary>
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate void EventCallbackDelegate(IntPtr eventTrace);
}

/// <summary>
/// EVENT_TRACE_HEADER 的托管映射（x64，48 字节）：Size/Flags/Class（Type+Level+Version）/ThreadId/ProcessId/TimeStamp/Guid/时间字段。
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct EventTraceHeader
{
    /// <summary>头部总长度（含事件数据，输出时可不用）。</summary>
    [FieldOffset(0)]
    public ushort Size;

    /// <summary>字段类型标志（保留）。</summary>
    [FieldOffset(2)]
    public ushort FieldTypeFlags;

    /// <summary>Class 联合：低字节 Type、次字节 Level、高字 Version。</summary>
    [FieldOffset(4)]
    public uint Version;

    /// <summary>生成事件的线程 ID。</summary>
    [FieldOffset(8)]
    public uint ThreadId;

    /// <summary>生成事件的进程 ID（注意：网络事件由独立线程记录，归属 PID 以事件数据中的 PID 字段为准）。</summary>
    [FieldOffset(12)]
    public uint ProcessId;

    /// <summary>事件时间戳（FILETIME，100ns 自 1601-01-01 UTC）。</summary>
    [FieldOffset(16)]
    public long TimeStamp;

    /// <summary>事件类别 GUID（TcpIp 为 <see cref="EtwNative.TcpIpGuid"/>）。</summary>
    [FieldOffset(24)]
    public Guid Guid;

    /// <summary>事件类型（Class.Type，低字节）。</summary>
    public readonly int Type => (int)(Version & 0xFF);

    /// <summary>事件级别（Class.Level）。</summary>
    public readonly int Level => (int)((Version >> 8) & 0xFF);
}

/// <summary>EVENT_TRACE 的托管映射（x64，88 字节）：经典回调参数指向此结构。</summary>
[StructLayout(LayoutKind.Explicit, Size = 88)]
internal struct EventTrace
{
    /// <summary>事件头。</summary>
    [FieldOffset(0)]
    public EventTraceHeader Header;

    /// <summary>事件实例 ID。</summary>
    [FieldOffset(48)]
    public uint InstanceId;

    /// <summary>父实例 ID。</summary>
    [FieldOffset(52)]
    public uint ParentInstanceId;

    /// <summary>事件数据指针（MOF 数据）。</summary>
    [FieldOffset(72)]
    public IntPtr MofData;

    /// <summary>事件数据长度（字节）。</summary>
    [FieldOffset(80)]
    public uint MofLength;
}

/// <summary>TRACE_LOGFILE_HEADER 占位（x64，280 字节；仅用于保持 EVENT_TRACE_LOGFILEW 的偏移，不读取内容）。</summary>
[StructLayout(LayoutKind.Explicit, Size = 280)]
internal struct TraceLogfileHeader
{
}

/// <summary>EVENT_TRACE_LOGFILEW 的托管映射（x64，448 字节；显式偏移，字符串以原生指针传入）。</summary>
[StructLayout(LayoutKind.Explicit, Size = 448)]
internal struct EventTraceLogfileW
{
    /// <summary>日志文件名（实时会话为 NULL）。</summary>
    [FieldOffset(0)]
    public IntPtr LogFileName;

    /// <summary>实时会话名（指向原生 UTF-16 字符串）。</summary>
    [FieldOffset(8)]
    public IntPtr LoggerName;

    /// <summary>当前时间（输出）。</summary>
    [FieldOffset(16)]
    public long CurrentTime;

    /// <summary>已读缓冲数（输出）。</summary>
    [FieldOffset(24)]
    public uint BuffersRead;

    /// <summary>处理模式（输入）：<see cref="EtwNative.RealTimeMode"/> 为实时。</summary>
    [FieldOffset(28)]
    public uint ProcessTraceMode;

    /// <summary>最近处理的事件（输出）。</summary>
    [FieldOffset(32)]
    public EventTrace CurrentEvent;

    /// <summary>会话/文件头信息（输出，不读取）。</summary>
    [FieldOffset(120)]
    public TraceLogfileHeader LogfileHeader;

    /// <summary>缓冲回调（可选，NULL）。</summary>
    [FieldOffset(400)]
    public IntPtr BufferCallback;

    /// <summary>缓冲大小（输出）。</summary>
    [FieldOffset(408)]
    public uint BufferSize;

    /// <summary>已填充字节（输出）。</summary>
    [FieldOffset(412)]
    public uint Filled;

    /// <summary>丢失事件数（未使用）。</summary>
    [FieldOffset(416)]
    public uint EventsLost;

    /// <summary>经典事件回调函数指针（<see cref="EtwNative.EventCallbackDelegate"/>）。</summary>
    [FieldOffset(424)]
    public IntPtr EventCallback;

    /// <summary>输出：是否为 NT Kernel Logger 会话。</summary>
    [FieldOffset(432)]
    public uint IsKernelTrace;

    /// <summary>上下文指针（经典回调不传递，置零）。</summary>
    [FieldOffset(440)]
    public IntPtr Context;
}

/// <summary>EVENT_TRACE_PROPERTIES 的托管映射（x64，120 字节；用于 StartTrace/ControlTrace）。</summary>
[StructLayout(LayoutKind.Explicit, Size = 120)]
internal struct EventTraceProperties
{
    /// <summary>整个属性缓冲区大小（WNode.BufferSize）。</summary>
    [FieldOffset(0)]
    public uint WnodeBufferSize;

    /// <summary>WNode 时间戳（置零）。</summary>
    [FieldOffset(16)]
    public long WnodeTimeStamp;

    /// <summary>会话控制 GUID（NT Kernel Logger 置 SystemTraceControlGuid）。</summary>
    [FieldOffset(24)]
    public Guid WnodeGuid;

    /// <summary>时钟类型（1 = QPC）。</summary>
    [FieldOffset(40)]
    public uint WnodeClientContext;

    /// <summary>WNode 标志（<see cref="EtwNative.WnodeFlagTracedGuid"/>）。</summary>
    [FieldOffset(44)]
    public uint WnodeFlags;

    /// <summary>每个缓冲大小（KB）。</summary>
    [FieldOffset(48)]
    public uint BufferSize;

    /// <summary>最小缓冲数。</summary>
    [FieldOffset(52)]
    public uint MinimumBuffers;

    /// <summary>最大缓冲数。</summary>
    [FieldOffset(56)]
    public uint MaximumBuffers;

    /// <summary>最大文件大小（实时模式不用）。</summary>
    [FieldOffset(60)]
    public uint MaximumFileSize;

    /// <summary>日志模式（<see cref="EtwNative.RealTimeMode"/>）。</summary>
    [FieldOffset(64)]
    public uint LogFileMode;

    /// <summary>刷新间隔（秒）。</summary>
    [FieldOffset(68)]
    public uint FlushTimer;

    /// <summary>启用的内核事件标志（<see cref="EtwNative.EnableNetworkTcpIp"/>）。</summary>
    [FieldOffset(72)]
    public uint EnableFlags;

    /// <summary>日志老化限制（实时模式置 0）。</summary>
    [FieldOffset(76)]
    public int AgeLimit;

    /// <summary>会话线程 ID（输出）。</summary>
    [FieldOffset(104)]
    public long LoggerThreadId;

    /// <summary>日志文件名偏移（实时会话置 0）。</summary>
    [FieldOffset(112)]
    public uint LogFileNameOffset;

    /// <summary>会话名偏移（指向属性结构之后的 UTF-16 会话名）。</summary>
    [FieldOffset(116)]
    public uint LoggerNameOffset;
}
