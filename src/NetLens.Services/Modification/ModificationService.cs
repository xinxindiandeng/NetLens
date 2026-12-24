namespace NetLens.Services.Modification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Recapture;

/// <summary>
/// 改包命令服务（主文档 §5 <c>ModificationService</c>）：草案规划、校验预览、按通道执行、回抓期望登记、中止与拦截判决提交。
/// 规划/校验/通道执行算法在 <see cref="IModificationEngine"/>（Modules.Rules），本服务只做编排与轨迹落库。
/// </summary>
public sealed partial class ModificationService
{
    private const string Category = "NetLens.Services.Modification.ModificationService";

    private readonly IModificationEngine _engine;
    private readonly IRawInterceptController _rawIntercept;
    private readonly ILineageStore _lineage;
    private readonly RecaptureCorrelationService _correlator;
    private readonly ISessionStore _sessions;
    private readonly IEventBus _events;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IFaultReporter? _faults;
    private readonly IBreakpointController? _breakpoints;

    public ModificationService(
        IModificationEngine engine,
        IRawInterceptController rawIntercept,
        ILineageStore lineage,
        RecaptureCorrelationService correlator,
        ISessionStore sessions,
        IEventBus events,
        IClock? clock = null,
        ILogSink? log = null,
        IFaultReporter? faults = null,
        IBreakpointController? breakpoints = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(rawIntercept);
        ArgumentNullException.ThrowIfNull(lineage);
        ArgumentNullException.ThrowIfNull(correlator);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(events);
        _engine = engine;
        _rawIntercept = rawIntercept;
        _lineage = lineage;
        _correlator = correlator;
        _sessions = sessions;
        _events = events;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
        _faults = faults;
        _breakpoints = breakpoints;
    }

    /// <summary>改包阶段变化事件（发布到事件总线并转发给本地订阅者）。</summary>
    public event Action<ModificationStageChangedEvent>? ModificationStageChanged;

    /// <summary>当前等待判决的原始包拦截项（不支持拦截时为空）。</summary>
    public IReadOnlyList<PendingIntercept> GetPendingIntercepts() => _rawIntercept.Pending;

    /// <summary>当前处于等待中的断点会话（调试/界面展示用；未注入断点控制器时为空）。</summary>
    public IReadOnlyList<BreakpointSession> ActiveBreakpoints => _breakpoints?.Active ?? [];

    /// <summary>规划改包草案并建立轨迹。</summary>
    public async Task<ModificationPlan> PlanAsync(ModificationPlanRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var plan = _engine.BuildPlan(request, null, null);
        var now = _clock.UtcNow;
        var lineageId = Guid.NewGuid();
        var seed = new TrafficLineage(
            lineageId,
            plan.SessionId ?? 0,
            $"改包计划 {plan.Channel}",
            plan.SourcePacketId,
            plan.SourceExchangeId,
            ModificationStage.Planned,
            [],
            [],
            plan,
            [],
            now,
            now);
        try
        {
            lineageId = await _lineage.EnsureLineageAsync(seed, ct).ConfigureAwait(false);
            plan = plan with { LineageId = lineageId };
            var node = new LineageNode(
                0,
                lineageId,
                LineageNodeKind.Original,
                ModificationStage.Planned,
                now,
                plan.SourcePacketId,
                plan.SourceExchangeId,
                null,
                null,
                plan.Plane,
                plan.Channel,
                "改包计划",
                plan.Plane == MutationPlane.Application ? "应用平面语义编辑" : $"算子 {plan.ResolvedOps.Count} 项",
                plan.Id.ToString("N"));
            await AppendNodeSafeAsync(node, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailed("PlanAsync", ex);
            plan = plan with { LineageId = lineageId };
        }

        _log.Write(new LogEntry(
            now,
            LogLevel.Info,
            Category,
            LogEvents.ModificationPlanCreated,
            $"Modification plan created: {plan.Id} channel={plan.Channel} ops={plan.ResolvedOps.Count}"));
        return plan;
    }

    /// <summary>校验改包计划并产出干跑预览。</summary>
    public async Task<ModificationValidation> ValidateAsync(ModificationPlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ct.ThrowIfCancellationRequested();
        var loaded = await LoadPacketAsync(plan.SourcePacketId, ct).ConfigureAwait(false);
        var validation = _engine.Validate(plan, loaded?.View);
        LogValidation(plan, validation);
        return validation;
    }

    /// <summary>提交原始包拦截判决。</summary>
    public async Task SubmitInterceptDecisionAsync(Guid interceptId, RawInterceptDecision decision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (interceptId == Guid.Empty)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "mod.invalid_intercept", "Intercept id is required."));
        }

        try
        {
            await _rawIntercept.SubmitDecisionAsync(interceptId, decision, ct).ConfigureAwait(false);
        }
        catch (NetLensException ex)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, LogEvents.ModificationExecutionFailed, $"Intercept decision failed: {ex.Error.Code}"));
            throw;
        }
    }
}
