namespace NetLens.Modules.Capture;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Principal;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// Windows ETW 归属事件源（主文档 §21.4.3「ETW 兜底（可选）」）：创建一个实时 NT Kernel Logger 会话并启用
/// <c>EVENT_TRACE_FLAG_NETWORK_TCPIP</c>，通过经典事件回调接收 TcpIp 事件（connect/accept/send/recv，含 PID 与两端），
/// 解码为 <see cref="NetworkOwnerEvent"/> 放入有界并发队列，由 <c>AppScopeFilter</c> 按时间窗拉取并兜底短连接归属。
/// </summary>
/// <remarks>
/// 生命周期与降级：
/// <list type="bullet">
/// <item>需要 Windows + 管理员权限；非管理员/非 Windows/会话被其他工具（如 WPR）占用时 <see cref="IsAvailable"/> 或
///   <see cref="Start"/> 返回 <c>false</c> 与中文原因，上层记 <c>ATR-2001</c> 并回退“仅系统连接表”路径，不影响抓包；</item>
/// <item>实时消费线程由 <c>ProcessTrace</c> 阻塞驱动，<see cref="Stop"/> 通过 ControlTrace 停止会话 + CloseTrace + Join 收尾；</item>
/// <item>回调运行在 ETW 线程：不抛异常、不阻塞、不分配大对象；队列溢出只丢弃并计数（<see cref="DroppedEvents"/>）；</item>
/// <item>NT Kernel Logger 是系统唯一内核日志会话，若已被 WMI/WPR 等占用则无法挂接（返回错误 183），这是可接受的降级。</item>
/// </list>
/// 若要在无管理员环境验证端到端归属链路，测试使用假 <see cref="IEtwNetworkOwnerSource"/> 注入固定事件即可。
/// </remarks>
public sealed class WindowsEtwNetworkOwnerSource : IEtwNetworkOwnerSource, IDisposable
{
    /// <summary>事件队列上限（条）；溢出丢弃最新事件并计入 <see cref="DroppedEvents"/>。</summary>
    public const int MaxBufferedEvents = 16384;

    /// <summary>单次 <see cref="DrainEvents"/> 最多取出的事件数（防止长时间未拉取时单次占用过长）。</summary>
    private const int DrainBatch = 4096;

    /// <summary>单条事件数据合理上限（字节）；TcpIp 事件远小于此，超限视为异常数据跳过。</summary>
    private const int MaxEventDataBytes = 512;

    private readonly ConcurrentQueue<NetworkOwnerEvent> _queue = new();
    private readonly object _gate = new();
    private EtwNative.EventCallbackDelegate? _callback;
    private IntPtr _propertiesPtr;
    private long _traceHandle;
    private Thread? _thread;
    private int _bufferedCount;
    private long _droppedEvents;
    private long _callbackErrors;
    private long _tracerErrors;

    /// <inheritdoc />
    public bool IsAvailable(out string? reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            reason = "ETW 归属兜底仅支持 Windows（NT Kernel Logger）。";
            return false;
        }

        if (!IsAdministrator())
        {
            reason = "ETW 归属兜底需要管理员权限（NT Kernel Logger 实时会话）。";
            return false;
        }

        reason = null;
        return true;
    }

    /// <inheritdoc />
    public bool Start(out string? reason)
    {
        lock (_gate)
        {
            reason = null;
            if (_traceHandle != 0)
            {
                return true;
            }

            if (!IsAvailable(out reason))
            {
                return false;
            }

            if (IntPtr.Size != 8)
            {
                reason = "ETW 归属兜底当前仅支持 64 位进程（事件结构按 x64 布局）。";
                return false;
            }

            IntPtr properties = IntPtr.Zero;
            IntPtr namePtr = IntPtr.Zero;
            var opened = false;
            try
            {
                properties = BuildProperties();
                var status = EtwNative.StartTraceW(out _, EtwNative.KernelLoggerName, properties);
                if (status != 0)
                {
                    reason = DescribeStartError(status);
                    return false;
                }

                namePtr = Marshal.StringToHGlobalUni(EtwNative.KernelLoggerName);
                _callback = new EtwNative.EventCallbackDelegate(OnEventTrace);
                var logfile = new EventTraceLogfileW
                {
                    LogFileName = IntPtr.Zero,
                    LoggerName = namePtr,
                    ProcessTraceMode = EtwNative.RealTimeMode,
                    EventCallback = Marshal.GetFunctionPointerForDelegate(_callback),
                };
                var handle = EtwNative.OpenTraceW(ref logfile);
                if (handle == -1 || handle == 0)
                {
                    var openError = Marshal.GetLastWin32Error();
                    _ = EtwNative.ControlTraceW(0, EtwNative.KernelLoggerName, properties, EtwNative.EventTraceControlStop);
                    reason = $"OpenTrace 打开实时 ETW 会话失败（Win32 {openError}）。";
                    return false;
                }

                // 成功：属性缓冲区所有权移交字段，供 Stop 的 ControlTrace 使用；回调委托由字段保活防止 GC。
                _traceHandle = handle;
                _propertiesPtr = properties;
                properties = IntPtr.Zero;
                opened = true;
                _thread = new Thread(ProcessLoop) { IsBackground = true, Name = "NetLens-ETW-TcpIp" };
                _thread.Start();
                return true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                reason = $"启动 ETW 实时会话异常：{ex.Message}";
                CleanupLocked();
                return false;
            }
            finally
            {
                if (namePtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(namePtr);
                }

                if (!opened)
                {
                    _callback = null;
                    if (properties != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(properties);
                    }
                }
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<NetworkOwnerEvent> DrainEvents()
    {
        if (_queue.IsEmpty)
        {
            return Array.Empty<NetworkOwnerEvent>();
        }

        var list = new List<NetworkOwnerEvent>(Math.Min(Volatile.Read(ref _bufferedCount), DrainBatch));
        while (list.Count < DrainBatch && _queue.TryDequeue(out var evt))
        {
            Interlocked.Decrement(ref _bufferedCount);
            list.Add(evt);
        }

        return list;
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (_gate)
        {
            var handle = _traceHandle;
            var properties = _propertiesPtr;
            var thread = _thread;
            _traceHandle = 0;
            _propertiesPtr = IntPtr.Zero;
            _thread = null;

            if (handle != 0)
            {
                _ = EtwNative.CloseTrace(handle);
            }

            if (properties != IntPtr.Zero)
            {
                _ = EtwNative.ControlTraceW(0, EtwNative.KernelLoggerName, properties, EtwNative.EventTraceControlStop);
                Marshal.FreeHGlobal(properties);
            }

            if (thread is not null && thread != Thread.CurrentThread)
            {
                thread.Join(TimeSpan.FromSeconds(2));
            }

            _callback = null;
        }
    }

    /// <summary>当前队列中待拉取的事件数。</summary>
    public int BufferedCount => Volatile.Read(ref _bufferedCount);

    /// <summary>因队列满被丢弃的事件累计数。</summary>
    public long DroppedEvents => Interlocked.Read(ref _droppedEvents);

    /// <summary>回调解码异常累计数（已隔离，不影响采集）。</summary>
    public long CallbackErrors => Interlocked.Read(ref _callbackErrors);

    /// <summary>ProcessTrace 线程异常累计数。</summary>
    public long TracerErrors => Interlocked.Read(ref _tracerErrors);

    /// <inheritdoc />
    public void Dispose() => Stop();

    private void ProcessLoop()
    {
        var handle = _traceHandle;
        try
        {
            _ = EtwNative.ProcessTrace([handle], 1, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Interlocked.Increment(ref _tracerErrors);
        }
    }

    /// <summary>ETW 经典事件回调：只处理 TcpIp 类别且布局受支持的事件，异常全部隔离。</summary>
    private void OnEventTrace(IntPtr eventTracePtr)
    {
        try
        {
            if (eventTracePtr == IntPtr.Zero)
            {
                return;
            }

            var trace = Marshal.PtrToStructure<EventTrace>(eventTracePtr);
            if (trace.Header.Guid != EtwNative.TcpIpGuid)
            {
                return;
            }

            var type = trace.Header.Type;
            if (!EtwTcpIpEventDecoder.IsSupported(type))
            {
                return;
            }

            var length = (int)trace.MofLength;
            if (trace.MofData == IntPtr.Zero || length <= 0 || length > MaxEventDataBytes)
            {
                return;
            }

            var data = new byte[length];
            Marshal.Copy(trace.MofData, data, 0, length);
            var timestamp = ToTimestamp(trace.Header.TimeStamp);
            if (EtwTcpIpEventDecoder.TryDecode(type, data, timestamp, out var evt) && evt is not null)
            {
                Enqueue(evt);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Interlocked.Increment(ref _callbackErrors);
        }
    }

    private void Enqueue(NetworkOwnerEvent evt)
    {
        if (Interlocked.Increment(ref _bufferedCount) > MaxBufferedEvents)
        {
            Interlocked.Decrement(ref _bufferedCount);
            Interlocked.Increment(ref _droppedEvents);
            return;
        }

        _queue.Enqueue(evt);
    }

    private void CleanupLocked()
    {
        var handle = _traceHandle;
        var properties = _propertiesPtr;
        _traceHandle = 0;
        _propertiesPtr = IntPtr.Zero;
        if (handle != 0)
        {
            _ = EtwNative.CloseTrace(handle);
        }

        if (properties != IntPtr.Zero)
        {
            _ = EtwNative.ControlTraceW(0, EtwNative.KernelLoggerName, properties, EtwNative.EventTraceControlStop);
            Marshal.FreeHGlobal(properties);
        }

        _thread = null;
    }

    /// <summary>构造 StartTrace 所需的属性缓冲区（属性结构 + UTF-16 会话名），调用方负责释放。</summary>
    private static IntPtr BuildProperties()
    {
        var ptr = Marshal.AllocHGlobal(EtwNative.PropertiesBufferBytes);
        Marshal.Copy(new byte[EtwNative.PropertiesBufferBytes], 0, ptr, EtwNative.PropertiesBufferBytes);
        var props = new EventTraceProperties
        {
            WnodeBufferSize = EtwNative.PropertiesBufferBytes,
            WnodeGuid = EtwNative.SystemTraceControlGuid,
            WnodeClientContext = 1,
            WnodeFlags = EtwNative.WnodeFlagTracedGuid,
            BufferSize = 64,
            MinimumBuffers = 4,
            MaximumBuffers = 16,
            LogFileMode = EtwNative.RealTimeMode,
            FlushTimer = 1,
            EnableFlags = EtwNative.EnableNetworkTcpIp,
            LogFileNameOffset = 0,
            LoggerNameOffset = EtwNative.PropertiesSize,
        };
        Marshal.StructureToPtr(props, ptr, false);
        var nameChars = EtwNative.KernelLoggerName.ToCharArray();
        Marshal.Copy(nameChars, 0, IntPtr.Add(ptr, EtwNative.PropertiesSize), nameChars.Length);
        return ptr;
    }

    private static bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static string DescribeStartError(int status) => status switch
    {
        EtwNative.ErrorAlreadyExists => "NT Kernel Logger 会话已被占用（其他抓包/跟踪工具正在使用），ETW 归属兜底降级为未启用。",
        EtwNative.ErrorAccessDenied => "创建 NT Kernel Logger 会话被拒绝（需要管理员权限）。",
        _ => $"StartTrace 创建 NT Kernel Logger 会话失败（Win32 {status}）。",
    };

    private static DateTimeOffset ToTimestamp(long fileTime)
    {
        try
        {
            return DateTimeOffset.FromFileTime(fileTime);
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTimeOffset.UtcNow;
        }
    }
}
