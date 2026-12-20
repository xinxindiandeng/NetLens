namespace NetLens.Modules.TShark;

using System.Buffers.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>
/// TShark 未知协议兜底解析器：把整帧写成临时 pcap，调用 <c>tshark -n -r &lt;file&gt; -T ek</c>，
/// 用 <see cref="TSharkEkParser"/> 解析 EK JSON，并把“内置解析链之后的未知协议层”投影为 <see cref="ProtocolNode"/> 子树。
/// </summary>
/// <remarks>
/// 约束（主文档 §4.16 / §16 进程治理）：
/// 1) 可选增强：进程缺失/启动失败/超时/非零退出/EK 解析失败均只记日志（<c>TSH-2001</c>/<c>TSH-2002</c>）并返回 <c>false</c>，
///    管线保持原有未知载荷结果，绝不阻断抓包与内置解析；
/// 2) 参数数组传参、无 shell、临时文件用后即删；
/// 3) 并发上限 <c>MaxConcurrent</c>（默认 2，共享 tshark 进程槽位），单包超时（默认 5 秒）；
/// 4) 连续失败达到阈值（默认 3 次）后熔断 60 秒并回退内置解析，冷却结束自动半开重试；
/// 5) 成功结果按“整帧内容哈希 + 切片范围 + 链路类型”做有界 LRU 缓存（默认 2048 条），避免同帧重复起进程。
/// </remarks>
public sealed class TSharkFallbackDissector : IFallbackDissector, IDisposable
{
    private const string LogCategory = "NetLens.Modules.TShark.TSharkFallbackDissector";
    private const int DefaultMaxConcurrent = 2;
    private const int DefaultCacheSize = 2048;
    private const int DefaultFailureThreshold = 3;
    private const long DefaultCircuitOpenMs = 60_000;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    private static readonly HashSet<string> BuiltInFilterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "eth", "vlan", "sll", "null", "ip", "ipv6", "arp", "icmp", "icmpv6", "tcp", "udp", "http", "dns",
    };

    private readonly string _tsharkPath;
    private readonly ITSharkProcessRunner _runner;
    private readonly ILogSink _log;
    private readonly TimeSpan _timeout;
    private readonly int _cacheSize;
    private readonly int _failureThreshold;
    private readonly long _circuitOpenMs;
    private readonly Func<long> _clock;
    private readonly SemaphoreSlim _gate;
    private readonly Dictionary<CacheKey, LinkedListNode<CacheEntry>> _cacheIndex = [];
    private readonly LinkedList<CacheEntry> _cacheOrder = new();
    private readonly object _cacheLock = new();
    private readonly object _breakerLock = new();
    private int _consecutiveFailures;
    private long _circuitOpenUntilTicks;
    private bool _disposed;

    /// <summary>构造兜底解析器。</summary>
    /// <param name="tsharkPath">tshark 可执行文件绝对路径（由 <see cref="TSharkLocator"/> 解析）。</param>
    /// <param name="runner">子进程运行器（缺省 <see cref="TSharkProcessHost"/>；测试可注入假实现）。</param>
    /// <param name="log">日志接收器（缺省丢弃）。</param>
    /// <param name="maxConcurrent">并发 tshark 进程上限（缺省 2）。</param>
    /// <param name="cacheSize">结果 LRU 缓存条数上限（缺省 2048）。</param>
    /// <param name="timeout">单包解析超时（缺省 5 秒）。</param>
    /// <param name="failureThreshold">连续失败熔断阈值（缺省 3）。</param>
    /// <param name="circuitOpenMs">熔断冷却毫秒数（缺省 60000）。</param>
    /// <param name="clock">单调时钟（毫秒；缺省 <see cref="Environment.TickCount64"/>，测试用）。</param>
    public TSharkFallbackDissector(
        string tsharkPath,
        ITSharkProcessRunner? runner = null,
        ILogSink? log = null,
        int maxConcurrent = DefaultMaxConcurrent,
        int cacheSize = DefaultCacheSize,
        TimeSpan? timeout = null,
        int failureThreshold = DefaultFailureThreshold,
        long circuitOpenMs = DefaultCircuitOpenMs,
        Func<long>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tsharkPath);
        _tsharkPath = tsharkPath;
        _runner = runner ?? new TSharkProcessHost();
        _log = log ?? NullLogSink.Instance;
        _timeout = timeout is { } t && t > TimeSpan.Zero ? t : DefaultTimeout;
        _cacheSize = Math.Max(1, cacheSize);
        _failureThreshold = Math.Max(1, failureThreshold);
        _circuitOpenMs = Math.Max(0, circuitOpenMs);
        _clock = clock ?? (() => Environment.TickCount64);
        _gate = new SemaphoreSlim(Math.Max(1, maxConcurrent), Math.Max(1, maxConcurrent));
    }

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new(
        "TShark 兜底解析",
        "tshark",
        ProtocolLayer.Application,
        Priority: 1000,
        DefaultPorts: null,
        PatternHint: "未知传输载荷/未知协议层经 tshark EK 深度解析",
        RequiresReassembly: false);

    /// <summary>当前缓存的解析结果条数（诊断/测试用）。</summary>
    public int CacheCount
    {
        get
        {
            lock (_cacheLock)
            {
                return _cacheOrder.Count;
            }
        }
    }

    /// <summary>连续失败次数（达到阈值后熔断；成功后清零，诊断/测试用）。</summary>
    public int ConsecutiveFailures
    {
        get
        {
            lock (_breakerLock)
            {
                return _consecutiveFailures;
            }
        }
    }

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context)
    {
        if (context.Length <= 0)
        {
            return false;
        }

        lock (_breakerLock)
        {
            if (_consecutiveFailures < _failureThreshold)
            {
                return true;
            }

            var now = _clock();
            if (now < _circuitOpenUntilTicks)
            {
                return false;
            }

            // 冷却结束：半开重试（清零计数，下一次失败会重新计数并再次熔断）。
            _consecutiveFailures = 0;
            _circuitOpenUntilTicks = 0;
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryDissect(in DissectionContext context, out DissectionResult result)
    {
        result = default!;
        if (context.Length <= 0 || !CanDissect(in context))
        {
            return false;
        }

        var key = KeyOf(in context);
        if (TryGetCached(key, out var cached))
        {
            result = new DissectionResult(cached!, IsComplete: true);
            return true;
        }

        if (!_gate.Wait(_timeout))
        {
            RecordFailure(LogEvents.TSharkProcessFailed, $"等待 tshark 并发槽位超时（{_timeout.TotalSeconds:0.#} 秒）。");
            return false;
        }

        try
        {
            // 等槽位期间可能已有同帧解析完成：二次查缓存避免重复起进程。
            if (TryGetCached(key, out cached))
            {
                result = new DissectionResult(cached!, IsComplete: true);
                return true;
            }

            string? tempPath = null;
            try
            {
                tempPath = WriteTempPcap(in context);
                var run = _runner.Run(_tsharkPath, ["-n", "-r", tempPath, "-T", "ek"], _timeout);
                if (!run.Succeeded)
                {
                    RecordFailure(LogEvents.TSharkProcessFailed, $"tshark 进程失败：{DescribeFailure(run)}");
                    return false;
                }

                if (!TSharkEkParser.TryParse(run.StandardOutput, out var layers, out var parseError))
                {
                    RecordFailure(LogEvents.TSharkEkParseFailed, $"tshark EK JSON 解析失败：{parseError}");
                    return false;
                }

                var node = ProjectNode(layers, in context);
                if (node is null)
                {
                    // 进程与解析均正常，只是没有发现内置链之后的新协议：不算失败，保持管线原“未知”结论。
                    RegisterSuccess();
                    return false;
                }

                RegisterSuccess();
                StoreCached(key, node);
                result = new DissectionResult(node, IsComplete: true);
                return true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                RecordFailure(LogEvents.TSharkProcessFailed, $"tshark 兜底执行异常：{ex.Message}");
                return false;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }

    private static CacheKey KeyOf(in DissectionContext context) =>
        new(HashFrame(context.Frame.Span), context.Offset, context.Length, context.LinkType);

    private static ulong HashFrame(ReadOnlySpan<byte> data)
    {
        // FNV-1a 64：仅用于同帧缓存键，无需密码学强度。
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offsetBasis;
        foreach (var value in data)
        {
            hash = unchecked((hash ^ value) * prime);
        }

        return hash;
    }

    private bool TryGetCached(CacheKey key, out ProtocolNode? node)
    {
        lock (_cacheLock)
        {
            if (_cacheIndex.TryGetValue(key, out var entry))
            {
                // 命中即移到链表头（最近使用）。
                _cacheOrder.Remove(entry);
                _cacheOrder.AddFirst(entry);
                node = entry.Value.Node;
                return true;
            }
        }

        node = null;
        return false;
    }

    private void StoreCached(CacheKey key, ProtocolNode node)
    {
        lock (_cacheLock)
        {
            if (_cacheIndex.TryGetValue(key, out var existing))
            {
                _cacheOrder.Remove(existing);
                _cacheIndex.Remove(key);
            }

            var entry = new LinkedListNode<CacheEntry>(new CacheEntry(key, node));
            _cacheOrder.AddFirst(entry);
            _cacheIndex[key] = entry;
            while (_cacheOrder.Count > _cacheSize)
            {
                var oldest = _cacheOrder.Last!;
                _cacheOrder.RemoveLast();
                _cacheIndex.Remove(oldest.Value.Key);
            }
        }
    }

    private void RegisterSuccess()
    {
        lock (_breakerLock)
        {
            _consecutiveFailures = 0;
            _circuitOpenUntilTicks = 0;
        }
    }

    private void RecordFailure(string eventId, string message)
    {
        var tripped = false;
        var failures = 0;
        lock (_breakerLock)
        {
            _consecutiveFailures++;
            failures = _consecutiveFailures;
            if (failures >= _failureThreshold)
            {
                _circuitOpenUntilTicks = _clock() + _circuitOpenMs;
                tripped = true;
            }
        }

        var suffix = tripped
            ? $"，连续失败 {failures} 次，已熔断 {_circuitOpenMs / 1000.0:0.#} 秒并回退内置解析"
            : string.Empty;
        _log.Write(new LogEntry(
            DateTimeOffset.UtcNow,
            LogLevel.Warn,
            LogCategory,
            eventId,
            message + suffix));
    }

    private static string DescribeFailure(TSharkRunResult run)
    {
        if (!run.Started)
        {
            return run.Error ?? "进程启动失败";
        }

        if (run.TimedOut)
        {
            return $"进程执行超时：{run.Error ?? "超过时限未退出"}";
        }

        var detail = FirstNonEmptyLine(run.StandardError) ?? FirstNonEmptyLine(run.StandardOutput);
        var reason = detail is null ? $"退出码 {run.ExitCode}" : $"退出码 {run.ExitCode}：{Truncate(detail, 200)}";
        return reason;
    }

    private static string? FirstNonEmptyLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            return line;
        }

        return null;
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..maxLength] + "…";

    private static string WriteTempPcap(in DissectionContext context)
    {
        // 写单包 libpcap 文件（全局头 24B + 记录头 16B + 整帧）：DLT 取上下文链路类型，时间戳填 0（tshark 不依赖）。
        var frame = context.Frame.Span;
        var bytes = new byte[24 + 16 + frame.Length];
        var span = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0xA1B2C3D4u);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], 4);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 262144);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], (uint)Math.Max(0, context.LinkType));
        BinaryPrimitives.WriteUInt32LittleEndian(span[32..], (uint)frame.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[36..], (uint)frame.Length);
        frame.CopyTo(span[40..]);

        var tempPath = Path.Combine(Path.GetTempPath(), $"netlens-tshark-{Guid.NewGuid():N}.pcap");
        File.WriteAllBytes(tempPath, bytes);
        return tempPath;
    }

    private static void TryDeleteFile(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 临时文件清理失败不影响解析结果；交由系统临时目录清理。
        }
    }

    private static ProtocolNode? ProjectNode(IReadOnlyList<TSharkLayer> layers, in DissectionContext context)
    {
        // 找到内置父层在 tshark 层列表中的位置，只取它之后的新协议层；父层缺失时跳过内置协议层前缀，避免重复挂接。
        var start = 0;
        if (context.Parent is { } parent)
        {
            var found = false;
            for (var i = 0; i < layers.Count; i++)
            {
                if (string.Equals(layers[i].FilterName, parent.FilterName, StringComparison.OrdinalIgnoreCase))
                {
                    start = i + 1;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                while (start < layers.Count && BuiltInFilterNames.Contains(layers[start].FilterName))
                {
                    start++;
                }
            }
        }

        var picked = new List<TSharkLayer>();
        for (var i = start; i < layers.Count; i++)
        {
            var name = layers[i].FilterName;
            if (string.Equals(name, "frame", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "data", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith('_'))
            {
                continue;
            }

            picked.Add(layers[i]);
        }

        if (picked.Count == 0)
        {
            return null;
        }

        // 按 EK 层顺序从深到浅串成单链子树；所有节点共享同一未知载荷切片范围（tshark 不提供字节偏移）。
        ProtocolNode? child = null;
        for (var i = picked.Count - 1; i >= 0; i--)
        {
            var layer = picked[i];
            child = new ProtocolNode(
                layer.Protocol,
                layer.FilterName,
                layer.DisplayName,
                context.Offset,
                context.Length,
                layer.Summary,
                layer.Fields,
                children: child is null ? null : [child]);
        }

        return child;
    }

    private readonly record struct CacheKey(ulong FrameHash, int Offset, int Length, int LinkType);

    private readonly record struct CacheEntry(CacheKey Key, ProtocolNode Node);
}
