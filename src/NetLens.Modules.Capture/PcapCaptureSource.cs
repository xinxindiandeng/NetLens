namespace NetLens.Modules.Capture;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// Npcap 实时抓包源：<c>pcap_create → 配置 → pcap_activate → pcap_next_ex</c> 轮询交付原始帧。
/// </summary>
/// <remarks>
/// 停止条件按优先级：取消令牌（Ctrl+C，视为正常收尾不抛异常）→ 达到 <see cref="CaptureOpenOptions.MaxPackets"/> →
/// 达到 <see cref="CaptureOpenOptions.Duration"/>。每次 <c>pcap_next_ex</c> 最多阻塞读取超时（默认 100ms），
/// 因此取消/时长判定延迟不超过一个读取周期。
/// </remarks>
public sealed class PcapCaptureSource : ICaptureSource
{
    private const int DefaultReadTimeoutMs = 100;
    private const int MinReadTimeoutMs = 10;
    private const int MaxReadTimeoutMs = 1000;

    private IntPtr _handle;
    private int _linkType;
    private int _readTimeoutMs = DefaultReadTimeoutMs;
    private TimeSpan _duration;
    private long _maxPackets;
    private long _packets;
    private long _bytes;
    private long _sequence;
    private long _dropped;
    private long _interfaceDropped;
    private readonly Stopwatch _elapsed = new();

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities => new(
        SupportsKernelFilter: true,
        SupportsPromiscuous: true,
        SupportsLoopback: true,
        RequiresElevation: true,
        MaxSnaplen: 262144);

    /// <inheritdoc />
    public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();

        // pcap_create / pcap_activate 是阻塞式原生调用（部分虚拟网卡会卡住数秒），交线程池执行，
        // 否则 UI 线程 await 时会把界面一起冻住（抓包中热加入网卡同样走这里）。
        // ponytail: 打开本身不可取消，取消令牌只在开跑前拦一次；真正的上限是驱动卡多久。
        return new ValueTask(Task.Run(() => OpenCore(options), ct));
    }

    private void OpenCore(CaptureOpenOptions options)
    {
        if (!PcapNative.IsAvailable(out var unavailableReason))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "capture.source.unavailable", $"抓包源不可用：{unavailableReason ?? "Npcap"}"));
        }

        if (options.Interfaces is not { Count: > 0 })
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "capture.live.missing_interface", "实时抓包必须指定网络接口。"));
        }

        var deviceId = ResolveDeviceId(options.Interfaces[0]);
        var snaplen = Math.Clamp(options.SnapLen > 0 ? options.SnapLen : 262144, 68, 262144);
        var timeoutMs = options.ReadTimeout is { } timeout
            ? (int)Math.Clamp(timeout.TotalMilliseconds, MinReadTimeoutMs, MaxReadTimeoutMs)
            : DefaultReadTimeoutMs;
        var bufferMb = Math.Clamp(options.BufferSizeMB > 0 ? options.BufferSizeMB : 16, 1, 1024);

        var errorBuffer = new byte[PcapNative.NativeErrorBufferSize];
        var handle = PcapNative.pcap_create(deviceId, errorBuffer);
        if (handle == IntPtr.Zero)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Network,
                "capture.live.open_failed",
                $"创建抓包句柄失败：{PcapNative.DecodeErrorBuffer(errorBuffer)}",
                Hint: "请检查接口名称是否正确，以及 Npcap 是否已安装。"));
        }

        try
        {
            CheckSet(PcapNative.pcap_set_snaplen(handle, snaplen), handle, "capture.live.configure_failed", "设置快照长度失败。");
            CheckSet(PcapNative.pcap_set_promisc(handle, options.Promiscuous ? 1 : 0), handle, "capture.live.configure_failed", "设置混杂模式失败。");
            CheckSet(PcapNative.pcap_set_timeout(handle, timeoutMs), handle, "capture.live.configure_failed", "设置读取超时失败。");
            CheckSet(PcapNative.pcap_set_buffer_size(handle, bufferMb * 1024 * 1024), handle, "capture.live.configure_failed", "设置内核缓冲区失败。");

            if (options.ImmediateMode)
            {
                TryEnableImmediateMode(handle);
            }

            var activate = PcapNative.pcap_activate(handle);
            if (activate < 0)
            {
                throw MapActivateFailure(activate, handle);
            }

            if (!string.IsNullOrWhiteSpace(options.BpfFilter))
            {
                ApplyFilter(handle, options.BpfFilter.Trim());
            }

            _handle = handle;
            _linkType = PcapNative.pcap_datalink(handle);
            _readTimeoutMs = timeoutMs;
            _duration = options.Duration is { } duration && duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
            _maxPackets = options.MaxPackets is { } max && max > 0 ? max : 0;
            _packets = 0;
            _bytes = 0;
            _sequence = 0;
            _dropped = 0;
            _interfaceDropped = 0;
            _elapsed.Restart();
        }
        catch
        {
            PcapNative.pcap_close(handle);
            throw;
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var handle = _handle;
        if (handle == IntPtr.Zero)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "capture.live.not_open", "抓包源尚未打开。"));
        }

        while (true)
        {
            // 取消（Ctrl+C）按正常收尾处理：结束枚举而不抛异常，让上层把已读批次落库并完成会话。
            if (ct.IsCancellationRequested)
            {
                yield break;
            }

            if (_maxPackets > 0 && _packets >= _maxPackets)
            {
                yield break;
            }

            if (_duration > TimeSpan.Zero && _elapsed.Elapsed >= _duration)
            {
                yield break;
            }

            var rc = PcapNative.pcap_next_ex(handle, out var headerPointer, out var dataPointer);
            if (rc == 0)
            {
                // 读取超时：让出一次调度（不额外等待定时器），使上层能在无报文间隙按 FlushInterval 刷新批次；
                // 阻塞调用本身已等待超时周期，不会空转占满 CPU。
                await Task.Yield();
                continue;
            }

            if (rc == -2)
            {
                yield break;
            }

            if (rc < 0)
            {
                throw new NetLensException(new ErrorInfo(
                    ErrorKind.Network,
                    "capture.live.read_failed",
                    $"读取抓包数据失败：{GetErrorText(handle)}"));
            }

            if (headerPointer == IntPtr.Zero || dataPointer == IntPtr.Zero)
            {
                continue;
            }

            var seconds = Marshal.ReadInt32(headerPointer);
            var microseconds = Marshal.ReadInt32(headerPointer, 4);
            var captured = (int)Math.Min(Marshal.ReadInt32(headerPointer, 8), CaptureLimits.MaxPacketBytes);
            var original = Math.Max(captured, Marshal.ReadInt32(headerPointer, 12));
            if (captured <= 0)
            {
                continue;
            }

            var data = new byte[captured];
            Marshal.Copy(dataPointer, data, 0, captured);
            _packets++;
            _bytes += captured;
            _sequence++;
            yield return new RawPacket(
                data,
                LinkType: _linkType,
                InterfaceId: 0,
                Timestamp: ToTimestamp(seconds, microseconds),
                OriginalLength: original,
                SourceKind: CaptureSourceKind.Pcap,
                SourceSequence: _sequence,
                SourceIndex: (int)_sequence);
        }
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(CancellationToken ct)
    {
        var handle = Interlocked.Exchange(ref _handle, IntPtr.Zero);
        if (handle != IntPtr.Zero)
        {
            try
            {
                if (PcapNative.pcap_stats(handle, out var stats) == 0)
                {
                    _dropped = stats.Dropped;
                    _interfaceDropped = stats.InterfaceDropped;
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                // 统计接口缺失不影响关闭。
            }

            PcapNative.pcap_close(handle);
        }

        _elapsed.Stop();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics()
    {
        var handle = _handle;
        if (handle != IntPtr.Zero && PcapNative.pcap_stats(handle, out var stats) == 0)
        {
            _dropped = stats.Dropped;
            _interfaceDropped = stats.InterfaceDropped;
        }

        return new CaptureStatisticsSnapshot(_packets, _dropped, _bytes, _interfaceDropped);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>把选择器解析为实际设备路径：优先使用 Id（已是设备路径）；否则按名称精确匹配设备列表。</summary>
    private static string ResolveDeviceId(InterfaceSelector selector)
    {
        if (!string.IsNullOrWhiteSpace(selector.Id) && LooksLikeDevicePath(selector.Id))
        {
            return selector.Id;
        }

        var devices = PcapDeviceEnumerator.List();
        if (!string.IsNullOrWhiteSpace(selector.Id))
        {
            foreach (var device in devices)
            {
                if (string.Equals(device.Id, selector.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return device.Id;
                }
            }
        }

        var name = selector.Name ?? selector.Id;
        if (!string.IsNullOrWhiteSpace(name))
        {
            foreach (var device in devices)
            {
                if (string.Equals(device.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return device.Id;
                }
            }
        }

        throw new NetLensException(new ErrorInfo(
            ErrorKind.NotFound,
            "capture.live.interface_not_found",
            $"找不到网络接口：{name}",
            Hint: "运行 netlens capture --list 查看可用接口。"));
    }

    private static bool LooksLikeDevicePath(string value) =>
        value.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("rpcap://", StringComparison.OrdinalIgnoreCase);

    private static void TryEnableImmediateMode(IntPtr handle)
    {
        try
        {
            // 立即模式让驱动不等待缓冲超时，控制台实时显示更及时；旧 WinPcap 无此导出则忽略。
            _ = PcapNative.pcap_set_immediate_mode(handle, 1);
        }
        catch (EntryPointNotFoundException)
        {
            // 旧版库不支持立即模式，退回超时轮询。
        }
    }

    private static void ApplyFilter(IntPtr handle, string expression)
    {
        var program = default(PcapNative.BpfProgram);
        try
        {
            if (PcapNative.pcap_compile(handle, ref program, expression, 1, 0xFFFFFFFF) != 0 || PcapNative.pcap_setfilter(handle, ref program) != 0)
            {
                throw new NetLensException(new ErrorInfo(
                    ErrorKind.Validation,
                    "capture.live.invalid_filter",
                    $"BPF 过滤表达式无效：{GetErrorText(handle)}",
                    Hint: "例如：tcp port 443、udp port 53、host 192.168.1.1。"));
            }
        }
        finally
        {
            PcapNative.pcap_freecode(ref program);
        }
    }

    private static void CheckSet(int result, IntPtr handle, string code, string message)
    {
        if (result != 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Network, code, $"{message}{GetErrorText(handle)}"));
        }
    }

    private static NetLensException MapActivateFailure(int activate, IntPtr handle)
    {
        var detail = GetErrorText(handle);
        return activate switch
        {
            -8 => new NetLensException(new ErrorInfo(
                ErrorKind.Permission,
                "capture.live.permission_denied",
                $"打开网卡失败：权限不足。{detail}",
                Hint: "请以管理员身份运行，或重新安装 Npcap 时勾选允许普通用户抓包。")),
            -5 => new NetLensException(new ErrorInfo(
                ErrorKind.NotFound,
                "capture.live.interface_not_found",
                $"打开网卡失败：设备不存在。{detail}",
                Hint: "运行 netlens capture --list 重新查看可用接口。")),
            -9 => new NetLensException(new ErrorInfo(
                ErrorKind.Network,
                "capture.live.interface_down",
                $"打开网卡失败：接口未启用。{detail}",
                Hint: "请先启用该网络接口后重试。")),
            _ => new NetLensException(new ErrorInfo(
                ErrorKind.Network,
                "capture.live.activate_failed",
                $"激活抓包句柄失败（{activate}）：{detail}")),
        };
    }

    private static string GetErrorText(IntPtr handle)
    {
        var error = PcapNative.ReadNativeString(PcapNative.pcap_geterr(handle));
        if (!string.IsNullOrWhiteSpace(error))
        {
            return error.Trim();
        }

        return "未知错误";
    }

    private static DateTimeOffset ToTimestamp(int seconds, int microseconds)
    {
        try
        {
            if (seconds <= 0)
            {
                return DateTimeOffset.UtcNow;
            }

            var usec = Math.Clamp(microseconds, 0, 999_999);
            return DateTimeOffset.FromUnixTimeSeconds(seconds).AddTicks(usec * 10L);
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTimeOffset.UtcNow;
        }
    }
}
