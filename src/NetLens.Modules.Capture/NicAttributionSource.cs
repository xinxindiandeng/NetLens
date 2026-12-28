namespace NetLens.Modules.Capture;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 网卡抓包进程归属装饰器：不丢弃任何包，仅按系统连接表（+ 归属历史缓存）为每个 TCP/UDP 包附带尽力而为的进程归属
/// （<see cref="RawPacket.Ownership"/>）。命中连接表为 High 置信度；未命中（ARP / ICMP / 未知连接等）保持原样（不伪造）。
/// 归属历史缓存保留短 TTL：短连接关闭或进程退出后，同一流后续包仍可归属（尾部包不丢归属）。
/// 与 <see cref="AppScopeCaptureSource"/> 的区别：不做目标范围过滤，只补充归属，用于「网卡通道」的进程分析 / 通信会话列。
/// 线程不安全：由单个抓包读取循环独占使用。
/// </summary>
public sealed class NicAttributionSource : ICaptureSource
{
    private static readonly TimeSpan DefaultOwnerRefreshInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan DefaultProcessRefreshInterval = TimeSpan.FromSeconds(1);
    private const long RetryIntervalMs = 500;
    private const long FlowOwnerTtlMs = 30_000;
    private const long KnownProcessTtlMs = 60_000;

    private readonly ICaptureSource _inner;
    private readonly IConnectionOwnerProvider _owners;
    private readonly IApplicationCatalog _catalog;
    private readonly long _ownerIntervalMs;
    private readonly long _processIntervalMs;
    private readonly RetryGate<PacketEndpoints> _ownerRetries = new(RetryIntervalMs);
    private readonly FlowOwnerCache _flowOwners = new(FlowOwnerTtlMs);
    private readonly Dictionary<int, KnownProcess> _known = [];
    private ConnectionOwnerIndex _index = new(Array.Empty<ConnectionOwnerEntry>());
    private Dictionary<int, RunningProcessInfo> _processes = [];
    private long _nextOwnerRefreshAt = long.MinValue;
    private long _nextProcessRefreshAt = long.MinValue;

    /// <summary>构造网卡归属装饰器。</summary>
    /// <param name="inner">内层抓包源。</param>
    /// <param name="owners">系统连接表读取器（归属索引来源）。</param>
    /// <param name="catalog">运行中进程目录（PID → 进程名 / 路径）。</param>
    /// <param name="ownerRefreshInterval">连接表刷新间隔；<c>null</c> 用默认 200ms，<see cref="TimeSpan.Zero"/> 表示每次判定都刷新（测试用）。</param>
    /// <param name="processRefreshInterval">进程快照刷新间隔；<c>null</c> 用默认 1 秒，<see cref="TimeSpan.Zero"/> 表示每次判定都刷新（测试用）。</param>
    public NicAttributionSource(
        ICaptureSource inner,
        IConnectionOwnerProvider owners,
        IApplicationCatalog catalog,
        TimeSpan? ownerRefreshInterval = null,
        TimeSpan? processRefreshInterval = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(owners);
        ArgumentNullException.ThrowIfNull(catalog);
        _inner = inner;
        _owners = owners;
        _catalog = catalog;
        _ownerIntervalMs = ToMilliseconds(ownerRefreshInterval ?? DefaultOwnerRefreshInterval);
        _processIntervalMs = ToMilliseconds(processRefreshInterval ?? DefaultProcessRefreshInterval);
    }

    /// <inheritdoc />
    public CaptureSourceKind Kind => _inner.Kind;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities => _inner.Capabilities with
    {
        SupportsProcessAttribution = true,
    };

    /// <inheritdoc />
    public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => _inner.OpenAsync(options, ct);

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var raw in _inner.ReadAsync(ct).WithCancellation(ct).ConfigureAwait(false))
        {
            yield return Attach(raw);
        }
    }

    /// <inheritdoc />
    public ValueTask PauseAsync(CancellationToken ct) => _inner.PauseAsync(ct);

    /// <inheritdoc />
    public ValueTask ResumeAsync(CancellationToken ct) => _inner.ResumeAsync(ct);

    /// <inheritdoc />
    public ValueTask SetKernelFilterAsync(string? bpf, CancellationToken ct) => _inner.SetKernelFilterAsync(bpf, ct);

    /// <inheritdoc />
    public ValueTask CloseAsync(CancellationToken ct) => _inner.CloseAsync(ct);

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics() => _inner.GetStatistics();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _inner.DisposeAsync();

    /// <summary>为单个原始包补充进程归属；无法解析端点或未命中归属时原样返回。</summary>
    /// <param name="raw">原始包。</param>
    private RawPacket Attach(RawPacket raw)
    {
        if (raw.Ownership is not null)
        {
            return raw;
        }

        var now = Environment.TickCount64;
        if (!PacketEndpointReader.TryRead(raw.Data.Span, raw.LinkType, out var endpoints))
        {
            RefreshOwnersIfDue(now);
            RefreshProcessesIfDue(now);
            return raw;
        }

        var owner = ResolveOwner(endpoints, now);
        RefreshOwnersIfDue(now);
        RefreshProcessesIfDue(now);
        if (owner is not { IsResolved: true } hit)
        {
            return raw;
        }

        var process = ResolveProcess(hit.Pid, now);
        if (process is null || string.IsNullOrWhiteSpace(process.Name))
        {
            return raw;
        }

        var ownership = new PacketOwnership(
            AppIdentityFactory.Create(process.Name, process.Path),
            process.Name,
            hit.Pid,
            process.Path,
            hit.Source,
            hit.Confidence);
        return raw with
        {
            OwnerPidHint = hit.Pid,
            OwnerSourceHint = hit.Source,
            OwnerConfidenceHint = hit.Confidence,
            Ownership = ownership,
        };
    }

    private OwnerMatch? ResolveOwner(PacketEndpoints endpoints, long now)
    {
        // 出站包源端是本地进程、入站包目的端是本地进程；环回包两端都可能命中，优先取发送端（源端）。
        var hit = ResolveSide(endpoints, sourceSide: true, now) ?? ResolveSide(endpoints, sourceSide: false, now);
        if (hit is not null || !_ownerRetries.TryEnter(endpoints))
        {
            return hit;
        }

        // 缓存窗口内新建的短连接不在旧快照里：同一端点 500ms 内最多强制刷新一次再重试。
        RefreshOwners(force: true);
        return ResolveSide(endpoints, sourceSide: true, now) ?? ResolveSide(endpoints, sourceSide: false, now);
    }

    private OwnerMatch? ResolveSide(PacketEndpoints endpoints, bool sourceSide, long now)
    {
        var pid = sourceSide
            ? _index.ResolveLocal(endpoints.Transport, endpoints.SrcAddress, endpoints.SrcPort, endpoints.DstAddress, endpoints.DstPort)
            : _index.ResolveLocal(endpoints.Transport, endpoints.DstAddress, endpoints.DstPort, endpoints.SrcAddress, endpoints.SrcPort);
        if (pid > 0)
        {
            var match = new OwnerMatch(
                pid,
                endpoints.Transport == ProtocolId.Tcp ? AppAttributionSource.WindowsTcpTable : AppAttributionSource.WindowsUdpTable,
                AttributionConfidence.High);
            _flowOwners.Set(endpoints, sourceSide, match, now);
            return match;
        }

        return _flowOwners.TryGet(endpoints, sourceSide, now);
    }

    private RunningProcessInfo? ResolveProcess(int pid, long now)
    {
        if (pid <= 0)
        {
            return null;
        }

        if (_processes.TryGetValue(pid, out var live))
        {
            if (live.Path is not null)
            {
                return live;
            }

            // 轻量快照不含路径：按需补充一次并缓存（进程退出后仍可用于尾部包归属）。
            var described = TryDescribe(pid);
            if (described is null)
            {
                return live;
            }

            var merged = live with
            {
                Name = string.IsNullOrWhiteSpace(live.Name) ? described.Name : live.Name,
                Path = described.Path,
            };
            _known[pid] = new KnownProcess(merged, now);
            return merged;
        }

        if (_known.TryGetValue(pid, out var cached) && now - cached.AtMs < KnownProcessTtlMs)
        {
            return cached.Process;
        }

        var fresh = TryDescribe(pid);
        if (fresh is not null)
        {
            _known[pid] = new KnownProcess(fresh, now);
        }

        return fresh;
    }

    private RunningProcessInfo? TryDescribe(int pid)
    {
        try
        {
            return _catalog.TryDescribe(pid);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private void RefreshOwnersIfDue(long now)
    {
        if (now >= _nextOwnerRefreshAt)
        {
            RefreshOwners();
            _nextOwnerRefreshAt = now + _ownerIntervalMs;
        }
    }

    private void RefreshOwners(bool force = false)
    {
        try
        {
            _index = new ConnectionOwnerIndex(_owners.Snapshot(force));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 连接表读取失败：保留上一次索引（可能为空），本批包不附归属但不丢包。
        }
    }

    private void RefreshProcessesIfDue(long now)
    {
        if (now < _nextProcessRefreshAt)
        {
            return;
        }

        try
        {
            var list = _catalog.ListProcessesBasic();
            var processes = new Dictionary<int, RunningProcessInfo>(list.Count);
            foreach (var process in list)
            {
                if (process.Pid > 0)
                {
                    processes[process.Pid] = process;
                }
            }

            _processes = processes;
            PruneKnown(now);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 进程快照失败：保留上一次快照，后续按需 TryDescribe 补齐。
        }

        _nextProcessRefreshAt = now + _processIntervalMs;
    }

    private void PruneKnown(long now)
    {
        if (_known.Count == 0)
        {
            return;
        }

        List<int>? expired = null;
        foreach (var pair in _known)
        {
            if (now - pair.Value.AtMs >= KnownProcessTtlMs)
            {
                (expired ??= []).Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var pid in expired)
        {
            _known.Remove(pid);
        }
    }

    private static long ToMilliseconds(TimeSpan interval) =>
        interval <= TimeSpan.Zero ? 0 : (long)Math.Min(interval.TotalMilliseconds, int.MaxValue);

    private readonly record struct KnownProcess(RunningProcessInfo Process, long AtMs);
}
