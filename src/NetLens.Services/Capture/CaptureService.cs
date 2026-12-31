namespace NetLens.Services.Capture;

using System.Collections.Concurrent;
using System.Diagnostics;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;
using NetLens.Services.Processing;

/// <summary>抓包服务：源打开 → 会话创建 → 批量读取 → 有序处理 → 会话关闭；失败时保证释放并记录事件码。</summary>
public sealed class CaptureService
{
    private readonly ISessionStore _store;
    private readonly CaptureSourceRegistry _registry;
    private readonly PacketBufferPool _pool;
    private readonly DissectorPipeline _pipeline;
    private readonly FlowTable _flows;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly IApplicationCatalog? _applications;
    private readonly IConnectionOwnerProvider? _connectionOwners;
    private readonly IEtwNetworkOwnerSource? _etwOwners;
    private readonly CaptureScopeController _scopes;
    private readonly IAppEventBus? _events;
    // F199 网卡增减热更新：运行中的多网卡会话登记于此，供运行期增删采集源（会话结束即注销）。
    private readonly ConcurrentDictionary<long, RunningMultiSource> _multiSessions = new();

    /// <summary>构造抓包服务。</summary>
    /// <param name="store">会话存储。</param>
    /// <param name="registry">抓包源工厂注册表。</param>
    /// <param name="pool">包缓冲池。</param>
    /// <param name="pipeline">解析管线。</param>
    /// <param name="flows">流表。</param>
    /// <param name="log">日志接收器（可空）。</param>
    /// <param name="clock">时钟（可空）。</param>
    /// <param name="applications">运行中进程目录（按应用抓包时必填；可空表示宿主未提供）。</param>
    /// <param name="connectionOwners">系统连接表读取器（按应用抓包时必填；可空表示宿主未提供）。</param>
    /// <param name="etwOwners">可选的 ETW 归属事件源（按应用抓包时作为短连接兜底；不可用/启动失败自动降级并记 ATR-2001）。</param>
    /// <param name="scopes">应用抓包范围控制器（会话中目标热更新用；<c>null</c> 使用独立默认实例，仅本服务可见）。</param>
    /// <param name="events">应用事件总线（可空；抓包起止发布 <see cref="CaptureStateChanged"/>，应用范围建立发布 <see cref="CaptureScopeChanged"/> 供目标条等界面投影）。</param>
    public CaptureService(
        ISessionStore store,
        CaptureSourceRegistry registry,
        PacketBufferPool pool,
        DissectorPipeline pipeline,
        FlowTable flows,
        ILogSink? log = null,
        IClock? clock = null,
        IApplicationCatalog? applications = null,
        IConnectionOwnerProvider? connectionOwners = null,
        IEtwNetworkOwnerSource? etwOwners = null,
        CaptureScopeController? scopes = null,
        IAppEventBus? events = null)
    {
        _store = store;
        _registry = registry;
        _pool = pool;
        _pipeline = pipeline;
        _flows = flows;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _applications = applications;
        _connectionOwners = connectionOwners;
        _etwOwners = etwOwners;
        _scopes = scopes ?? new CaptureScopeController();
        _events = events;
    }

    /// <summary>读取会话当前生效的应用抓包范围（未启用应用范围或会话不活动返回 <c>null</c>）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    public AppCaptureScope? GetAppScope(long sessionId) => _scopes.CurrentScope(sessionId);

    /// <summary>
    /// 会话中原子替换应用抓包范围（转发给 <see cref="ICaptureScopeController"/>；不中断抓包、不改变已有包与序号）。
    /// 失败返回结构化错误（<c>capture.app.invalid_session</c> / <c>capture.app.no_target</c> /
    /// <c>capture.app.session_not_active</c> / <c>capture.app.scope_not_enabled</c>）。
    /// </summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="scope">新的不可变应用抓包范围。</param>
    public Result<AppCaptureScope> UpdateAppScope(long sessionId, AppCaptureScope scope) => _scopes.UpdateScope(sessionId, scope);

    /// <summary>启动一次捕获并执行到源结束（离线源读到文件尾 / 实时源达到取消、时长或包数上限）。</summary>
    /// <param name="plan">捕获计划（模式、源类型、打开参数、会话名与批刷新策略）。</param>
    /// <param name="ct">取消令牌：触发后停止读取，已读取的批次仍会落库并正常完成会话（实时抓包 Ctrl+C 收尾路径）。</param>
    /// <param name="onPacket">可选的逐包观察者（宿主实时显示用）：在批次写入存储成功后回调，回调异常不影响抓包主链路。</param>
    public Task<CaptureSessionHandle> StartAsync(CaptureSessionPlan plan, CancellationToken ct, Action<PacketRecord>? onPacket = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var factory = _registry.Resolve(plan.SourceKind);
        if (!factory.IsAvailable(out var reason))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "capture.source.unavailable", $"抓包源不可用：{reason ?? plan.SourceKind.ToString()}"));
        }

        var batchMax = Math.Clamp(plan.BatchMax, 1, 4096);
        AppScopeFilter? appFilter = null;
        ICaptureSource source;
        if (plan.AppScope is { IsEmpty: false } appScope)
        {
            appFilter = CreateAppFilter(appScope);
            source = new AppScopeCaptureSource(factory.Create(), appFilter);
        }
        else
        {
            source = WithNicAttribution(factory.Create());
        }

        return StartCoreAsync(plan, source, appFilter is null ? null : [appFilter], onPacket, ct);
    }

    /// <summary>使用调用方提供的抓包源启动一次捕获（如 HAR 回放源）：不经过源工厂注册表，源由本方法负责关闭与释放。</summary>
    /// <param name="plan">捕获计划（模式、源类型、会话名与批刷新策略；应用范围字段不生效）。</param>
    /// <param name="source">由调用方构造的已打开/待打开抓包源。</param>
    /// <param name="ct">取消令牌（语义同 <see cref="StartAsync"/>）。</param>
    /// <param name="onPacket">可选的逐包观察者（语义同 <see cref="StartAsync"/>）。</param>
    public Task<CaptureSessionHandle> StartWithSourceAsync(CaptureSessionPlan plan, ICaptureSource source, CancellationToken ct, Action<PacketRecord>? onPacket = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(source);
        return StartCoreAsync(plan, source, appFilters: null, onPacket, ct);
    }

    /// <summary>
    /// 多源归并启动一次捕获（F199）：各源并行读取，按 <c>(Timestamp, SourcePriority, SourceSequence)</c> 归并后
    /// 走与单源完全相同的会话/批次处理链路；超水位迟到包追加到队尾并标 <c>IsLateArrival</c>，
    /// 迟到率超阈值时由归并源记 <c>ATR-2004</c>。单源场景请直接用 <see cref="StartAsync"/>（不引入水位延迟）。
    /// </summary>
    /// <param name="plan">捕获计划（模式、源类型、会话名与批刷新策略；应用范围字段不生效）。</param>
    /// <param name="sources">由调用方构造的源列表（索引即源优先级，越小越优先；全部由本方法负责关闭与释放）。</param>
    /// <param name="watermark">归并水位（缺省 20 ms，允许 5–100 ms）。</param>
    /// <param name="ct">取消令牌（语义同 <see cref="StartAsync"/>）。</param>
    /// <param name="onPacket">可选的逐包观察者（语义同 <see cref="StartAsync"/>）。</param>
    public Task<CaptureSessionHandle> StartMultiSourceAsync(
        CaptureSessionPlan plan,
        IReadOnlyList<ICaptureSource> sources,
        TimeSpan? watermark,
        CancellationToken ct,
        Action<PacketRecord>? onPacket = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sources);
        return StartCoreAsync(plan, new MergedCaptureSource(sources, watermark, _log, _clock), appFilters: null, onPacket, ct);
    }

    /// <summary>
    /// 多网卡多源启动一次捕获（F199 启动入口）：每张网卡一个独立驱动源（单句柄只能抓一张网卡），
    /// 按接口顺序作源优先级归并到同一会话；应用范围过滤器逐源生效（与单源语义一致）。
    /// </summary>
    /// <param name="plan">捕获计划（模式、源类型、会话名与批刷新策略；<c>Options.Interfaces</c> 被逐接口覆盖，提供 <paramref name="perSourceOptions"/> 时以它为准）。</param>
    /// <param name="interfaces">网卡选择器列表（至少一个；多于一个时走归并链路）。</param>
    /// <param name="watermark">归并水位（缺省 20 ms，允许 5–100 ms）。</param>
    /// <param name="ct">取消令牌（语义同 <see cref="StartAsync"/>）。</param>
    /// <param name="onPacket">可选的逐包观察者（语义同 <see cref="StartAsync"/>）。</param>
    /// <param name="perSourceOptions">逐网卡打开参数（可选；非空时数量须与 <paramref name="interfaces"/> 一致，逐索引覆盖由 <c>plan.Options</c> 派生的参数，如逐卡 BPF）。</param>
    public Task<CaptureSessionHandle> StartMultiInterfaceAsync(
        CaptureSessionPlan plan,
        IReadOnlyList<InterfaceSelector> interfaces,
        TimeSpan? watermark,
        CancellationToken ct,
        Action<PacketRecord>? onPacket = null,
        IReadOnlyList<CaptureOpenOptions>? perSourceOptions = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(interfaces);
        if (interfaces.Count == 0)
        {
            throw new ArgumentException("多网卡抓包至少需要一个网卡选择器。", nameof(interfaces));
        }

        if (perSourceOptions is not null && perSourceOptions.Count != interfaces.Count)
        {
            throw new ArgumentException("逐网卡打开参数数量必须与网卡选择器数量一致。", nameof(perSourceOptions));
        }

        var factory = _registry.Resolve(plan.SourceKind);
        if (!factory.IsAvailable(out var reason))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "capture.source.unavailable", $"抓包源不可用：{reason ?? plan.SourceKind.ToString()}"));
        }

        var appScope = plan.AppScope is { IsEmpty: false } scope ? scope : null;
        AppScopeFilter[]? filters = appScope is null ? null : new AppScopeFilter[interfaces.Count];
        var sources = new ICaptureSource[interfaces.Count];
        var sourceOptions = new CaptureOpenOptions[interfaces.Count];
        var handles = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < interfaces.Count; i++)
        {
            ICaptureSource created = factory.Create();
            // 每个源独占一个过滤器：AppScopeFilter 线程不安全（归属索引、重试栅栏、流归属缓存均无锁），
            // 多源共用一个实例会在并行读取泵下互相破坏内部状态，表现为随机丢包/错判归属。
            sources[i] = filters is null
                ? WithNicAttribution(created)
                : new AppScopeCaptureSource(created, filters[i] = CreateAppFilter(appScope!));
            sourceOptions[i] = perSourceOptions?[i] ?? plan.Options with { Interfaces = [interfaces[i]] };
            handles[interfaces[i].Id] = i;
        }

        var merged = new MergedCaptureSource(sources, watermark, _log, _clock, sourceOptions);
        return StartCoreAsync(plan, merged, filters, onPacket, ct, new RunningMultiSource(factory, plan.Options, appScope, merged, handles));
    }

    /// <summary>
    /// 运行期热加入一张采集网卡（F199 网卡增减热更新）：不中断会话，新源并入同一归并链路；
    /// 新源时间戳若落后于已释放游标，其包会被标为迟到包追加队尾（不影响已提交包序）。
    /// </summary>
    /// <param name="sessionId">运行中的多网卡会话 ID。</param>
    /// <param name="selector">待加入的网卡选择器。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<bool>> AddCaptureInterfaceAsync(long sessionId, InterfaceSelector selector, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (!_multiSessions.TryGetValue(sessionId, out var running))
        {
            return Result<bool>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "capture.multi.not_running",
                "当前为单网卡会话，热加入需先以多网卡启动。"));
        }

        ICaptureSource created = running.Factory.Create();
        // 热加入的源同样独占一个过滤器（多源共享会破坏 AppScopeFilter 的无锁内部状态），
        // 并登记到会话上，使后续目标热更新能覆盖这个新源。
        ICaptureSource source;
        if (running.AppScope is { } runningScope)
        {
            var filter = CreateAppFilter(_scopes.CurrentScope(sessionId) ?? runningScope);
            _scopes.AddFilter(sessionId, filter);
            source = new AppScopeCaptureSource(created, filter);
        }
        else
        {
            source = WithNicAttribution(created);
        }
        try
        {
            var handle = await running.Merged
                .AddSourceAsync(source, running.BaseOptions with { Interfaces = [selector] }, ct)
                .ConfigureAwait(false);
            lock (running.Handles)
            {
                running.Handles[selector.Id] = handle;
            }

            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Info,
                "NetLens.Services.Capture.CaptureService",
                LogEvents.CaptureSourceOpened,
                $"运行中热加入采集网卡：{selector.Name ?? selector.Id}（句柄 {handle}），会话 {sessionId}。",
                SessionId: sessionId));
            return Result<bool>.Success(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Warn,
                "NetLens.Services.Capture.CaptureService",
                LogEvents.CaptureSourceOpenFailed,
                $"热加入采集网卡失败：{selector.Name ?? selector.Id}，{ex.Message}",
                ex,
                SessionId: sessionId));
            return Result<bool>.Failure(ErrorClassifier.Classify(ex, "capture", "add_interface", false));
        }
    }

    /// <summary>
    /// 运行期热移除一张采集网卡（F199 网卡增减热更新）：只取消该源的读取泵并关闭该源，其余网卡继续采集。
    /// 拒绝移除最后一张网卡，避免会话被静默结束（用户以为仍在抓包）。
    /// </summary>
    /// <param name="sessionId">运行中的多网卡会话 ID。</param>
    /// <param name="interfaceId">网卡设备 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<bool>> RemoveCaptureInterfaceAsync(long sessionId, string interfaceId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(interfaceId);
        if (!_multiSessions.TryGetValue(sessionId, out var running))
        {
            return Result<bool>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "capture.multi.not_running",
                "当前为单网卡会话，热移除需先以多网卡启动。"));
        }

        int handle;
        lock (running.Handles)
        {
            if (!running.Handles.TryGetValue(interfaceId, out handle))
            {
                return Result<bool>.Failure(new ErrorInfo(
                    ErrorKind.NotFound,
                    "capture.multi.interface_not_attached",
                    $"网卡 {interfaceId} 不属于会话 {sessionId} 的采集源。"));
            }

            if (running.Handles.Count <= 1)
            {
                return Result<bool>.Failure(new ErrorInfo(
                    ErrorKind.Validation,
                    "capture.multi.last_interface",
                    "会话至少需要保留一张采集网卡；如需单网卡请停止后重新开始抓包。"));
            }
        }

        try
        {
            if (!await running.Merged.RemoveSourceAsync(handle).ConfigureAwait(false))
            {
                return Result<bool>.Failure(new ErrorInfo(
                    ErrorKind.NotFound,
                    "capture.multi.interface_not_attached",
                    $"网卡 {interfaceId} 已不在会话 {sessionId} 的归并源中。"));
            }

            lock (running.Handles)
            {
                running.Handles.Remove(interfaceId);
            }

            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Info,
                "NetLens.Services.Capture.CaptureService",
                LogEvents.SessionLifecycle,
                $"运行中热移除采集网卡：{interfaceId}（句柄 {handle}），会话 {sessionId}。",
                SessionId: sessionId));
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Warn,
                "NetLens.Services.Capture.CaptureService",
                LogEvents.CaptureSourceOpenFailed,
                $"热移除采集网卡失败：{interfaceId}，{ex.Message}",
                ex,
                SessionId: sessionId));
            return Result<bool>.Failure(ErrorClassifier.Classify(ex, "capture", "remove_interface", false));
        }
    }

    private async Task<CaptureSessionHandle> StartCoreAsync(
        CaptureSessionPlan plan,
        ICaptureSource source,
        AppScopeFilter[]? appFilters,
        Action<PacketRecord>? onPacket,
        CancellationToken ct,
        RunningMultiSource? multi = null)
    {
        var hasAppFilters = appFilters is { Length: > 0 };
        var batchMax = Math.Clamp(plan.BatchMax, 1, 4096);
        long sessionId = 0;
        var completed = false;
        var etwStarted = false;
        try
        {
            await source.OpenAsync(plan.Options, ct).ConfigureAwait(false);
            sessionId = await _store.CreateSessionAsync(plan.SessionName, plan.Mode, plan.SourceKind, plan.SourceFile, ct).ConfigureAwait(false);
            if (multi is not null)
            {
                _multiSessions[sessionId] = multi;
            }
            // 会话创建即登记为“抓包中”：应用模式挂接过滤器供目标热更新原子替换，网卡模式登记空占位以区分“非应用模式”与“未在抓包”。
            _scopes.Register(sessionId, appFilters ?? Array.Empty<AppScopeFilter>());
            await PublishAsync(new CaptureStateChanged(sessionId, Capturing: true)).ConfigureAwait(false);
            if (hasAppFilters && plan.AppScope is { } startedScope)
            {
                await PublishAsync(new CaptureScopeChanged(sessionId, startedScope, _clock.UtcNow)).ConfigureAwait(false);
            }
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, "NetLens.Services.Capture.CaptureService", LogEvents.CaptureSourceOpened, $"抓包源打开成功：{plan.SourceKind}，会话 {sessionId}。", SessionId: sessionId));
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, "NetLens.Services.Capture.CaptureService", LogEvents.SessionLifecycle, $"会话创建：{sessionId}", SessionId: sessionId));
            if (hasAppFilters && plan.AppScope is { } scope)
            {
                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Info,
                    "NetLens.Services.Capture.CaptureService",
                    LogEvents.CaptureSourceOpened,
                    $"应用范围已启用：目标 {scope.Targets.Count} 个（含子进程：{scope.IncludeChildren}），归属来源：系统连接表（Npcap 用户态后置过滤）。",
                    SessionId: sessionId));
            }

            if (hasAppFilters && _etwOwners is not null)
            {
                etwStarted = TryStartEtw(out var etwReason);
                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    etwStarted ? LogLevel.Info : LogLevel.Warn,
                    "NetLens.Services.Capture.CaptureService",
                    etwStarted ? LogEvents.CaptureSourceOpened : LogEvents.AttributionDegraded,
                    etwStarted
                        ? "ETW 归属兜底已启用（NT Kernel Logger TcpIp 事件，500ms 时间窗，连接表未命中时兜底短连接归属）。"
                        : $"ETW 归属兜底不可用，降级为仅系统连接表归属：{etwReason ?? "未知原因"}",
                    SessionId: sessionId));
            }

            var processing = new TrafficProcessingService(sessionId, _store, _pool, _pipeline, _flows, new CaptureSequencer(), _log);
            await ReadAllAsync(source, processing, batchMax, plan.FlushInterval, onPacket, ct).ConfigureAwait(false);
            if (hasAppFilters)
            {
                long kept = 0, droppedScope = 0, unresolved = 0, etw = 0;
                foreach (var filter in appFilters!)
                {
                    kept += filter.KeptCount;
                    droppedScope += filter.DroppedScopeCount;
                    unresolved += filter.UnresolvedCount;
                    etw += filter.EtwFallbackCount;
                }

                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Info,
                    "NetLens.Services.Capture.CaptureService",
                    LogEvents.SessionLifecycle,
                    $"应用过滤统计：保留 {kept}，范围外丢弃 {droppedScope}，未解析丢弃 {unresolved}，ETW 兜底 {etw}（{appFilters!.Length} 个采集源合计）。",
                    SessionId: sessionId));
            }

            var metrics = processing.Metrics;
            // 读取循环正常结束后用 None 收尾：实时抓包 Ctrl+C 触发取消时，ct 已取消但仍须完成会话并写入统计。
            await _store.CompleteSessionAsync(sessionId, metrics.PacketsIngested, metrics.BytesIngested, CancellationToken.None).ConfigureAwait(false);
            completed = true;
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, "NetLens.Services.Capture.CaptureService", LogEvents.SessionLifecycle, $"会话关闭：{sessionId}，包 {metrics.PacketsIngested}，字节 {metrics.BytesIngested}", SessionId: sessionId));
            return new CaptureSessionHandle(sessionId, plan.SessionName, plan.Mode, plan.SourceKind);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not NetLensException)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, "NetLens.Services.Capture.CaptureService", LogEvents.CaptureSourceOpenFailed, $"抓包执行失败：{ex.Message}", ex, SessionId: sessionId > 0 ? sessionId : null));
            throw new NetLensException(ErrorClassifier.Classify(ex, "capture", "start", false), ex);
        }
        finally
        {
            _scopes.Unregister(sessionId);
            if (sessionId > 0)
            {
                _multiSessions.TryRemove(sessionId, out _);
                await PublishAsync(new CaptureStateChanged(sessionId, Capturing: false)).ConfigureAwait(false);
            }
            if (etwStarted)
            {
                try
                {
                    _etwOwners?.Stop();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, "NetLens.Services.Capture.CaptureService", LogEvents.AttributionDegraded, $"停止 ETW 归属采集异常：{ex.Message}", SessionId: sessionId > 0 ? sessionId : null));
                }
            }

            await source.CloseAsync(CancellationToken.None).ConfigureAwait(false);
            await source.DisposeAsync().ConfigureAwait(false);
            if (!completed && sessionId > 0)
            {
                await TryCloseSessionAsync(sessionId).ConfigureAwait(false);
            }
        }
    }

    /// <summary>发布应用事件（总线可选；订阅者异常由总线隔离，不阻断抓包主流程）。</summary>
    private ValueTask PublishAsync<TAppEvent>(TAppEvent evt) =>
        _events is null ? ValueTask.CompletedTask : _events.PublishAsync(evt, CancellationToken.None);

    /// <summary>
    /// 为网卡通道抓包源附加进程归属装饰器（不丢包、只补归属）：宿主提供进程目录与系统连接表且连接表可用时启用；
    /// 否则原样返回内层源（列表归属列显示「未知」，不伪造）。
    /// </summary>
    private ICaptureSource WithNicAttribution(ICaptureSource source)
    {
        if (_applications is null || _connectionOwners is null || !_connectionOwners.IsAvailable(out _))
        {
            return source;
        }

        return new NicAttributionSource(source, _connectionOwners, _applications);
    }

    private AppScopeFilter CreateAppFilter(AppCaptureScope scope)
    {
        if (_applications is null || _connectionOwners is null)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.app.unavailable",
                "当前宿主未配置应用选择所需的进程目录或连接表读取器。",
                Hint: "请使用完整 CLI 组合根启动，或改用网卡过滤（--iface）。"));
        }

        if (!_applications.IsAvailable(out var catalogReason))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.app.catalog_unavailable",
                $"应用选择不可用：{catalogReason ?? "当前平台不支持"}",
                Hint: "当前版本应用定向抓包仅支持 Windows；其他系统请改用 --iface 网卡抓包或离线导入。"));
        }

        if (!_connectionOwners.IsAvailable(out var ownerReason))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.app.owner_table_unavailable",
                $"应用归属不可用：{ownerReason ?? "当前平台不支持"}",
                Hint: "应用过滤依赖系统 TCP/UDP 连接表（用户态后置归属）；请确认系统 API 可用。"));
        }

        return new AppScopeFilter(scope, _applications, _connectionOwners, etwOwners: _etwOwners);
    }

    private bool TryStartEtw(out string? reason)
    {
        try
        {
            if (_etwOwners is null)
            {
                reason = "未配置 ETW 归属事件源";
                return false;
            }

            if (!_etwOwners.IsAvailable(out reason))
            {
                return false;
            }

            return _etwOwners.Start(out reason);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            reason = $"ETW 采集启动异常：{ex.Message}";
            return false;
        }
    }

    private async Task TryCloseSessionAsync(long sessionId)
    {
        try
        {
            var count = await _store.CountPacketsAsync(sessionId, CancellationToken.None).ConfigureAwait(false);
            await _store.CompleteSessionAsync(sessionId, count, 0, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, "NetLens.Services.Capture.CaptureService", LogEvents.StorageWriteFailed, $"失败路径关闭会话异常：{ex.Message}", ex, SessionId: sessionId));
        }
    }

    /// <summary>
    /// 读取循环：按“批满 / 达到时间间隔 / 源结束”三个条件刷新批次。
    /// 定时刷新在等待下一个包的间隙里进行（等待 <c>MoveNextAsync</c> 与间隔计时赛跑），
    /// 因此稀疏流量下单个包也能在 <c>FlushInterval</c> 内落库并实时显示，而不是等到下一个包到来。
    /// 取消令牌触发时停止读取并正常返回（不抛异常），让已捕获的数据仍以成功路径完成会话；
    /// 源自身抛出的取消异常（如离线文件源）则在 <c>finally</c> 收尾当前批次后继续向上传播。
    /// </summary>
    private static async Task ReadAllAsync(
        ICaptureSource source,
        TrafficProcessingService processing,
        int batchMax,
        TimeSpan? flushInterval,
        Action<PacketRecord>? onPacket,
        CancellationToken ct)
    {
        var batch = new List<RawPacket>(batchMax);
        var intervalMs = flushInterval is { } interval && interval > TimeSpan.Zero ? interval.TotalMilliseconds : double.PositiveInfinity;
        var clock = Stopwatch.StartNew();
        var enumerator = source.ReadAsync(ct).GetAsyncEnumerator(ct);
        Task<bool>? moveNext = null;
        try
        {
            while (true)
            {
                moveNext ??= enumerator.MoveNextAsync().AsTask();

                // 等待下一个包的同时按间隔刷新已有批次：保证稀疏流量下的实时性。
                if (!moveNext.IsCompleted && batch.Count > 0 && !double.IsPositiveInfinity(intervalMs))
                {
                    var remainingMs = intervalMs - clock.Elapsed.TotalMilliseconds;
                    if (remainingMs <= 0)
                    {
                        await FlushAsync(processing, batch, onPacket).ConfigureAwait(false);
                        clock.Restart();
                        continue;
                    }

                    var delay = Task.Delay(TimeSpan.FromMilliseconds(remainingMs), CancellationToken.None);
                    var completed = await Task.WhenAny(moveNext, delay).ConfigureAwait(false);
                    if (completed != moveNext)
                    {
                        await FlushAsync(processing, batch, onPacket).ConfigureAwait(false);
                        clock.Restart();
                        continue;
                    }
                }

                var hasNext = await moveNext.ConfigureAwait(false);
                moveNext = null;
                if (!hasNext)
                {
                    break;
                }

                batch.Add(enumerator.Current);
                if (batch.Count >= batchMax || clock.Elapsed.TotalMilliseconds >= intervalMs)
                {
                    await FlushAsync(processing, batch, onPacket).ConfigureAwait(false);
                    clock.Restart();
                }

                if (ct.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            // 收尾：先让尚未完成的 MoveNext 落地（实时源会在读取超时后自行结束），再释放枚举器并落库剩余批次。
            // 收尾批次始终使用 None：即使已请求取消，也不丢弃已读取的包（落库很快，不阻塞退出）。
            if (moveNext is not null)
            {
                try
                {
                    await moveNext.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // 取消后源可能以异常结束未完成的 MoveNext：剩余批次仍按成功路径收尾。
                }
            }

            await enumerator.DisposeAsync().ConfigureAwait(false);
            if (batch.Count > 0)
            {
                await FlushAsync(processing, batch, onPacket).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask FlushAsync(TrafficProcessingService processing, List<RawPacket> batch, Action<PacketRecord>? onPacket)
    {
        await processing.IngestAsync(batch, CancellationToken.None, onPacket).ConfigureAwait(false);
        batch.Clear();
    }

    /// <summary>运行中的多网卡会话状态（F199 热更新）：热增删网卡时复用同一工厂/逐卡参数/应用范围。</summary>
    private sealed class RunningMultiSource(
        ICaptureSourceFactory factory,
        CaptureOpenOptions baseOptions,
        AppCaptureScope? appScope,
        MergedCaptureSource merged,
        Dictionary<string, int> handles)
    {
        /// <summary>网卡设备 ID → 归并源句柄（初始网卡句柄即其索引）；增删时在锁内访问。</summary>
        public Dictionary<string, int> Handles { get; } = handles;

        public ICaptureSourceFactory Factory { get; } = factory;

        /// <summary>会话级打开参数（热加入时按单接口覆盖 <c>Interfaces</c>，其余沿用会话配置）。</summary>
        public CaptureOpenOptions BaseOptions { get; } = baseOptions;

        /// <summary>会话启动时的应用范围（<c>null</c> 表示网卡模式）；热加入的源据此新建独立过滤器。</summary>
        public AppCaptureScope? AppScope { get; } = appScope;

        /// <summary>归并源（运行期增删网卡都落在它上面）。</summary>
        public MergedCaptureSource Merged { get; } = merged;
    }
}
