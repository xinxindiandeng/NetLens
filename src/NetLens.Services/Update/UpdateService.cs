namespace NetLens.Services.Update;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.Scheduling;

/// <summary>
/// 更新生命周期编排服务（主文档 §5 / §19.13 <c>UpdateService</c>）：检查（缓存上限/限流回退）→计划（模式/阻塞/磁盘）→
/// 下载校验暂存→应用（覆盖/局部/热插拔）→回滚→状态与历史；不含版本源 HTTP 解析、签名算法、文件事务与热插拔策略算法。
/// 后端未实现的能力由模块契约返回结构化错误/Unsupported，本服务如实传播，不伪造成功。
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const string Category = "NetLens.Services.Update.UpdateService";
    private const string DefaultTokenSecretKey = "github-token";
    private const int MaxRetainedPlans = 64;

    private readonly IReleaseFeed _feed;
    private readonly IUpdatePackageReader _packageReader;
    private readonly IUpdatePlanner _planner;
    private readonly IUpdateSafetyEvaluator _safety;
    private readonly IUpdateStager _stager;
    private readonly IUpdateApplier _applier;
    private readonly IUpdaterLauncher _launcher;
    private readonly IRollbackManager _rollbacks;
    private readonly IUpdateStateStore _states;
    private readonly IInstalledManifestStore _installed;
    private readonly ISecretStore? _secrets;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IFaultReporter? _faults;
    private readonly IModuleRegistry? _modules;
    private readonly Func<UpdateEnvironmentSnapshot>? _environmentProvider;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, UpdatePlan> _plans = [];
    private readonly Channel<UpdateProgress> _progress = Channel.CreateBounded<UpdateProgress>(
        new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = false, SingleWriter = false });
    private UpdateCheckResult? _lastCheck;
    private CancellationTokenSource? _operationCts;
    private int _disposed;

    /// <summary>构造更新服务。</summary>
    /// <param name="feed">版本源契约。</param>
    /// <param name="downloader">下载器契约。</param>
    /// <param name="packageReader">更新包读取契约。</param>
    /// <param name="verifier">清单/文件校验契约。</param>
    /// <param name="planner">计划生成契约。</param>
    /// <param name="safety">安全门禁契约。</param>
    /// <param name="stager">暂存契约。</param>
    /// <param name="applier">应用契约。</param>
    /// <param name="launcher">Updater 启动契约。</param>
    /// <param name="rollbacks">回滚点管理契约。</param>
    /// <param name="states">状态/设置存储契约。</param>
    /// <param name="installed">已安装清单存储契约。</param>
    /// <param name="secrets">凭据存储（可选）。</param>
    /// <param name="scheduler">任务调度契约。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="faults">故障上报（可选）。</param>
    /// <param name="modules">模块注册表（可选；用于环境快照的已加载模块）。</param>
    /// <param name="environmentProvider">环境快照提供器（可选；缺省为非抓包/非代理的保守快照）。</param>
    public UpdateService(
        IReleaseFeed feed,
        IUpdateDownloader downloader,
        IUpdatePackageReader packageReader,
        IUpdateManifestVerifier verifier,
        IUpdatePlanner planner,
        IUpdateSafetyEvaluator safety,
        IUpdateStager stager,
        IUpdateApplier applier,
        IUpdaterLauncher launcher,
        IRollbackManager rollbacks,
        IUpdateStateStore states,
        IInstalledManifestStore installed,
        ISecretStore? secrets,
        IWorkScheduler scheduler,
        IClock? clock = null,
        ILogSink? log = null,
        IFaultReporter? faults = null,
        IModuleRegistry? modules = null,
        Func<UpdateEnvironmentSnapshot>? environmentProvider = null)
    {
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(downloader);
        ArgumentNullException.ThrowIfNull(packageReader);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(safety);
        ArgumentNullException.ThrowIfNull(stager);
        ArgumentNullException.ThrowIfNull(applier);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(rollbacks);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(scheduler);
        _feed = feed;
        _packageReader = packageReader;
        _planner = planner;
        _safety = safety;
        _stager = stager;
        _applier = applier;
        _launcher = launcher;
        _rollbacks = rollbacks;
        _states = states;
        _installed = installed;
        _secrets = secrets;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
        _faults = faults;
        _modules = modules;
        _environmentProvider = environmentProvider;
    }

    /// <summary>检查更新：默认间隔内使用内存缓存；版本源不可用/限流时回退为不可用结果，不抛到调用方。</summary>
    /// <param name="force">是否跳过缓存。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<UpdateCheckResult> CheckAsync(bool force, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var state = await _states.LoadAsync(ct).ConfigureAwait(false);
        var settings = await _states.LoadSettingsAsync(ct).ConfigureAwait(false);
        var now = _clock.UtcNow;
        lock (_sync)
        {
            if (!force && _lastCheck is { } cached && now - cached.CheckedAt < settings.CheckInterval && !cached.RateLimited)
            {
                return cached with { IsCached = true };
            }
        }

        var request = new UpdateCheckRequest(
            state.CurrentVersion,
            settings.Channel,
            RuntimeCapabilities.Current,
            RuntimeInformation.RuntimeIdentifier,
            force);
        UpdateCheckResult result;
        try
        {
            result = await _feed.GetLatestAsync(request, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            LogWarn(LogEvents.UpdateRateLimited, $"更新源不可用，回退不可用结果：{ex.Error.Message}");
            ReportFault(FaultSeverity.Recoverable, "Check", ex.Error);
            result = new UpdateCheckResult(null, false, false, false, now, "unavailable");
        }

        if (result.RateLimited)
        {
            LogWarn(LogEvents.UpdateRateLimited, "版本源限流：返回缓存或不可用结果，退避后重试。");
        }

        var availability = EvaluateAvailability(result.Latest, settings, state.CurrentVersion);
        if (availability.Reason is not null)
        {
            LogInfo(LogEvents.UpdateVersionRejected, $"候选版本被拒绝：{result.Latest?.Version} {availability.Reason}");
        }

        if (availability.Incompatible)
        {
            LogError(LogEvents.UpdateIncompatible, $"发布与当前宿主版本不兼容：需要 ≥ {result.Latest?.Manifest?.MinHostVersion}");
            ReportFault(FaultSeverity.Degraded, "Check", new ErrorInfo(ErrorKind.Validation, "update.incompatible", "目标发布的最低宿主版本高于当前版本。"));
        }

        var adjusted = result with
        {
            IsUpdateAvailable = availability.IsAvailable,
            CheckedAt = now,
            Source = string.IsNullOrWhiteSpace(result.Source) ? _feed.Id : result.Source,
        };
        lock (_sync)
        {
            _lastCheck = adjusted;
        }

        await _states.SaveAsync(state with { LastCheckedAt = now }, ct).ConfigureAwait(false);
        LogInfo(LogEvents.UpdateCheckCompleted, $"更新检查完成：当前 {state.CurrentVersion}，最新 {result.Latest?.Version.ToString() ?? "无"}，可用={adjusted.IsUpdateAvailable}");
        return adjusted;
    }

    /// <summary>获取更新状态快照。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<UpdateStateSnapshot> GetStateAsync(CancellationToken ct) => _states.LoadAsync(ct);

    /// <summary>生成更新计划（干跑）：合并规划结果与安全门禁阻塞项。</summary>
    /// <param name="request">计划请求。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<UpdatePlan> PlanAsync(UpdatePlanRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var state = await _states.LoadAsync(ct).ConfigureAwait(false);
        var settings = await _states.LoadSettingsAsync(ct).ConfigureAwait(false);
        var release = request.Release ?? await FetchLatestReleaseAsync(state.CurrentVersion, settings, ct).ConfigureAwait(false);
        var mode = request.Mode ?? ResolveDefaultMode(release);
        var options = new UpdateApplyOptions(mode, request.ComponentIds);
        var env = CaptureEnvironment();
        var plan = _planner.CreatePlan(release, env, settings, options);
        var blockers = new List<UpdateBlocker>(plan.Blockers);
        blockers.AddRange(_safety.Evaluate(plan, env, settings));
        if (release.Version <= state.CurrentVersion)
        {
            blockers.Add(new UpdateBlocker("update.version_not_newer", UpdateBlockerSeverity.Blocker, $"目标版本 {release.Version} 不高于当前版本 {state.CurrentVersion}。"));
        }

        if (release.Manifest is { } manifest && !manifest.IsCompatibleWith(state.CurrentVersion))
        {
            blockers.Add(new UpdateBlocker("update.host_incompatible", UpdateBlockerSeverity.Blocker, $"目标版本要求宿主 ≥ {manifest.MinHostVersion}，当前 {state.CurrentVersion}。"));
            LogError(LogEvents.UpdateIncompatible, $"发布与当前宿主版本不兼容：需要 ≥ {manifest.MinHostVersion}");
        }

        var warnings = new List<string>(plan.Warnings);
        if (release.IsPrerelease && !request.IncludePrerelease)
        {
            warnings.Add("目标为预发布版本（未显式 IncludePrerelease）。");
        }

        if (mode == UpdateApplyMode.HotSwap && !plan.CanHotSwap && blockers.Count == 0)
        {
            blockers.Add(new UpdateBlocker("update.hotswap_not_supported", UpdateBlockerSeverity.Blocker, "目标组件未全部声明可热插拔。"));
        }

        var final = plan with { Blockers = [.. blockers.DistinctBy(static blocker => blocker.Code + "|" + blocker.ComponentId)], Warnings = warnings };
        lock (_sync)
        {
            _plans[final.PlanId] = final;
            while (_plans.Count > MaxRetainedPlans)
            {
                var oldest = _plans.Values.OrderBy(static item => item.CreatedAt).First();
                _plans.Remove(oldest.PlanId);
            }
        }

        if (final.IsBlocked)
        {
            LogWarn(LogEvents.UpdateEnvironmentBlocked, $"更新计划存在阻塞项：{DescribeBlockers(final)}");
        }

        LogInfo(LogEvents.UpdatePlanCreated, $"更新计划生成：{final.PlanId} 版本 {final.TargetVersion} 模式 {final.Mode} 阻塞={final.IsBlocked}");
        return final;
    }

    /// <summary>下载并暂存计划：成功后记录待生效计划；阻塞计划拒绝执行。</summary>
    /// <param name="planId">计划 ID。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<UpdatePlan> DownloadAndStageAsync(Guid planId, IProgress<UpdateProgress>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var plan = GetPlan(planId);
        if (plan.IsBlocked)
        {
            LogEnvironmentBlocked(plan);
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "update.plan_blocked", $"更新计划存在阻塞项：{DescribeBlockers(plan)}"));
        }

        var operation = ReplaceOperation();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, operation.Token);
        var started = Stopwatch.GetTimestamp();
        Publish(progress, new UpdateProgress(UpdateStage.Downloading, BytesDone: 0, BytesTotal: plan.DownloadBytes, Percent: 0, Message: "开始下载/暂存"));
        var reporter = new Progress<UpdateProgress>(update => Publish(progress, update));
        try
        {
            var result = await _stager.StageAsync(plan, reporter, linked.Token).ConfigureAwait(false);
            if (result.Error is not null || !result.IsStaged)
            {
                var error = result.Error ?? new ErrorInfo(ErrorKind.Storage, "update.staging_failed", "更新暂存失败。");
                LogError(LogEvents.UpdateVerifyFailed, $"暂存失败：{error.Message}");
                ReportFault(FaultSeverity.Degraded, "DownloadAndStage", error);
                Publish(progress, new UpdateProgress(UpdateStage.Failed, BytesDone: 0, BytesTotal: plan.DownloadBytes, Percent: 0, Message: error.Message, Elapsed: Stopwatch.GetElapsedTime(started)));
                throw new NetLensException(error);
            }

            Publish(progress, new UpdateProgress(
                UpdateStage.Staging,
                BytesDone: result.Bytes,
                BytesTotal: plan.DownloadBytes,
                Percent: 100,
                Message: $"暂存就绪（{result.FileCount} 个文件）",
                Elapsed: Stopwatch.GetElapsedTime(started)));
            var state = await _states.LoadAsync(linked.Token).ConfigureAwait(false);
            await _states.SaveAsync(state with
            {
                Stage = UpdateStage.Staging,
                PendingPlanId = plan.PlanId,
                PendingVersion = plan.TargetVersion.ToString(),
            }, linked.Token).ConfigureAwait(false);
            LogInfo(LogEvents.UpdateDownloadCompleted, $"下载/暂存完成：{plan.PlanId} {result.Bytes} 字节，文件 {result.FileCount}");
            return plan;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            LogWarn(LogEvents.UpdateRateLimited, "下载/暂存已被用户取消。");
            throw new NetLensException(new ErrorInfo(ErrorKind.Cancelled, "update.cancelled", "下载/暂存已取消。"));
        }
        finally
        {
            ClearOperation(operation);
        }
    }

    /// <summary>应用计划：干跑只返回效果摘要；阻塞计划需 Force；覆盖模式按需启动 Updater 安排重启；失败/取消返回结构化结果并记录历史。</summary>
    /// <param name="planId">计划 ID。</param>
    /// <param name="options">应用选项。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<UpdateResult> ApplyAsync(Guid planId, UpdateApplyOptions options, IProgress<UpdateProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        var plan = GetPlan(planId);
        var now = _clock.UtcNow;
        if (options.DryRun)
        {
            var dryComponents = plan.Components
                .Select(static component => new UpdateComponentResult(component.ComponentId, null, component.Version.ToString(), false, false, false, false, null))
                .ToArray();
            LogInfo(LogEvents.UpdatePlanCreated, $"干跑应用：{plan.PlanId} 版本 {plan.TargetVersion} 模式 {options.Mode} 阻塞={plan.IsBlocked}");
            return new UpdateResult(
                true,
                UpdateStage.Deferred,
                dryComponents,
                plan.RequiresRestart && options.Mode != UpdateApplyMode.HotSwap,
                false,
                null,
                null,
                now);
        }

        if (plan.IsBlocked && !options.Force)
        {
            var blockedError = new ErrorInfo(ErrorKind.Permission, "update.blocked", $"更新计划存在阻塞项：{DescribeBlockers(plan)}", Hint: "解除阻塞或显式 Force 后重试。");
            LogEnvironmentBlocked(plan);
            return new UpdateResult(false, UpdateStage.Failed, [], plan.RequiresRestart, false, null, blockedError, now);
        }

        var beforeState = await _states.LoadAsync(ct).ConfigureAwait(false);
        var operation = ReplaceOperation();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, operation.Token);
        var started = Stopwatch.GetTimestamp();
        Publish(progress, new UpdateProgress(UpdateStage.Applying, BytesDone: 0, BytesTotal: plan.DownloadBytes, Percent: 0, Message: "开始应用更新"));
        var reporter = new Progress<UpdateProgress>(update => Publish(progress, update));
        UpdateResult result;
        try
        {
            result = await _applier.ApplyAsync(plan, options, reporter, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            var cancelledError = new ErrorInfo(ErrorKind.Cancelled, "update.cancelled", "更新应用已取消。");
            LogError(LogEvents.UpdateApplyFailed, cancelledError.Message);
            return new UpdateResult(false, UpdateStage.Failed, [], plan.RequiresRestart, false, null, cancelledError, _clock.UtcNow);
        }
        catch (Exception ex)
        {
            var error = new ErrorInfo(ErrorKind.Internal, "update.apply_exception", $"更新应用异常：{ex.GetType().Name}。");
            LogError(LogEvents.UpdateApplyFailed, error.Message);
            ReportFault(FaultSeverity.Fatal, "Apply", error);
            return new UpdateResult(false, UpdateStage.Failed, [], plan.RequiresRestart, false, null, error, _clock.UtcNow);
        }
        finally
        {
            ClearOperation(operation);
        }

        var restartRequired = result.RestartRequired || plan.RequiresRestart;
        var restartScheduled = result.RestartScheduled;
        var finalResult = result;
        if (result.IsSuccess && options.Mode == UpdateApplyMode.Overwrite && restartRequired && options.RestartNow)
        {
            finalResult = await TryLaunchUpdaterAsync(plan, result, ct).ConfigureAwait(false);
            restartScheduled = finalResult.RestartScheduled;
        }

        if (finalResult.IsSuccess)
        {
            var installed = await _installed.LoadAsync(ct).ConfigureAwait(false);
            await _installed.SaveAsync(installed with { Version = plan.TargetVersion, UpdatedAt = _clock.UtcNow }, ct).ConfigureAwait(false);
            LogInfo(LogEvents.UpdateApplied, $"更新应用完成：{plan.TargetVersion}（{options.Mode}）");
        }
        else
        {
            var error = finalResult.Error ?? new ErrorInfo(ErrorKind.Internal, "update.apply_failed", "更新应用失败。");
            LogError(LogEvents.UpdateApplyFailed, $"更新应用失败：{error.Message}");
            ReportFault(FaultSeverity.Degraded, "Apply", error);
        }

        await SaveStateAfterApplyAsync(beforeState, plan, finalResult, restartRequired, restartScheduled, ct).ConfigureAwait(false);
        await _states.AppendHistoryAsync(
            new UpdateHistoryEntry(
                Guid.NewGuid(),
                beforeState.CurrentVersion,
                plan.TargetVersion,
                options.Mode,
                finalResult.FinalStage,
                _clock.UtcNow,
                finalResult.Components.Any(static component => component.RolledBack),
                finalResult.Error?.Code),
            ct).ConfigureAwait(false);
        Publish(progress, new UpdateProgress(
            finalResult.FinalStage,
            BytesDone: plan.DownloadBytes,
            BytesTotal: plan.DownloadBytes,
            Percent: finalResult.IsSuccess ? 100 : 0,
            Message: finalResult.IsSuccess
                ? (restartRequired ? (restartScheduled ? "更新已应用，等待重启生效" : "更新已应用") : "更新应用完成")
                : finalResult.Error?.Message,
            Elapsed: Stopwatch.GetElapsedTime(started)));
        return finalResult with { RestartRequired = restartRequired, RestartScheduled = restartScheduled };
    }

    /// <summary>回滚：按回滚点 ID、组件 ID 或最近回滚点执行；失败返回结构化结果不抛异常。</summary>
    /// <param name="rollbackPointId">回滚点 ID（可空）。</param>
    /// <param name="componentId">组件 ID（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<RollbackResult> RollbackAsync(Guid? rollbackPointId, string? componentId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var state = await _states.LoadAsync(ct).ConfigureAwait(false);
        var points = await _rollbacks.ListAsync(ct).ConfigureAwait(false);
        Guid? targetId = rollbackPointId;
        string? targetLabel = rollbackPointId?.ToString();
        if (targetId is null)
        {
            if (!string.IsNullOrWhiteSpace(componentId))
            {
                var matched = points.FirstOrDefault(point => point.ComponentIds.Contains(componentId, StringComparer.Ordinal));
                targetId = matched?.Id;
                targetLabel = componentId;
            }
            else
            {
                targetId = state.LastRollbackPointId ?? (points.Count > 0 ? points[0].Id : null);
                targetLabel = targetId?.ToString();
            }
        }

        if (targetId is null)
        {
            var notFound = new ErrorInfo(ErrorKind.NotFound, "update.rollback_point_not_found", "未找到可用的回滚点。");
            LogError(LogEvents.UpdateRollbackFailed, notFound.Message);
            return new RollbackResult(false, null, componentId, [], false, notFound, _clock.UtcNow);
        }

        var result = await _rollbacks.RollbackAsync(targetId.Value, ct).ConfigureAwait(false);
        if (componentId is not null)
        {
            result = result with { ComponentId = componentId };
        }

        if (!result.IsSuccess)
        {
            var error = result.Error ?? new ErrorInfo(ErrorKind.Internal, "update.rollback_failed", "回滚失败。");
            LogError(LogEvents.UpdateRollbackFailed, $"回滚失败：{targetLabel} {error.Message}");
            ReportFault(FaultSeverity.Degraded, "Rollback", error);
            return result with { Error = error };
        }

        var point = points.FirstOrDefault(item => item.Id == targetId.Value);
        var history = new List<UpdateHistoryEntry>(state.History)
        {
            new(
                Guid.NewGuid(),
                state.CurrentVersion,
                point?.Version ?? state.CurrentVersion,
                point?.Mode ?? UpdateApplyMode.Partial,
                UpdateStage.Completed,
                _clock.UtcNow,
                RolledBack: true,
                ErrorCode: null),
        };
        await _states.SaveAsync(state with
        {
            Stage = UpdateStage.Completed,
            PendingPlanId = null,
            PendingVersion = null,
            LastRollbackPointId = null,
            History = history,
        }, ct).ConfigureAwait(false);
        LogInfo(LogEvents.UpdateRollbackCompleted, $"回滚完成：{targetLabel}");
        return result;
    }

    /// <summary>离线更新包导入/仅校验：走同一清单与签名校验；失败抛出结构化 <see cref="NetLensException"/>。</summary>
    /// <param name="packagePath">包路径。</param>
    /// <param name="verifyOnly">是否仅校验。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<UpdatePackageInfo> ImportOfflineAsync(string packagePath, bool verifyOnly, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(packagePath))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "update.package_path_required", "更新包路径不能为空。"));
        }

        ct.ThrowIfCancellationRequested();
        if (!File.Exists(packagePath))
        {
            var missing = new ErrorInfo(ErrorKind.NotFound, "update.package_not_found", $"离线更新包不存在：{packagePath}。");
            LogError(LogEvents.UpdateVerifyFailed, missing.Message);
            ReportFault(FaultSeverity.Recoverable, "ImportOffline", missing);
            throw new NetLensException(missing);
        }

        UpdatePackageInfo info;
        try
        {
            info = await _packageReader.OpenAsync(packagePath, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            LogError(LogEvents.UpdateVerifyFailed, $"读取离线更新包失败：{ex.Error.Message}");
            ReportFault(FaultSeverity.Degraded, "ImportOffline", ex.Error);
            throw;
        }

        var fileCount = 0;
        await foreach (var _ in _packageReader.EnumerateFilesAsync(packagePath, ct).ConfigureAwait(false))
        {
            fileCount++;
        }

        if (!info.IsSigned || !info.IsTrusted)
        {
            var untrusted = new ErrorInfo(ErrorKind.Validation, "update.package_untrusted", $"离线更新包未通过签名/信任校验（已签名={info.IsSigned}，受信={info.IsTrusted}）。");
            LogError(LogEvents.UpdateVerifyFailed, untrusted.Message);
            ReportFault(FaultSeverity.Degraded, "ImportOffline", untrusted);
            throw new NetLensException(untrusted);
        }

        var state = await _states.LoadAsync(ct).ConfigureAwait(false);
        if (!info.Manifest.IsCompatibleWith(state.CurrentVersion))
        {
            var incompatible = new ErrorInfo(ErrorKind.Validation, "update.incompatible", $"更新包要求宿主 ≥ {info.Manifest.MinHostVersion}，当前 {state.CurrentVersion}。");
            LogError(LogEvents.UpdateIncompatible, incompatible.Message);
            ReportFault(FaultSeverity.Degraded, "ImportOffline", incompatible);
            throw new NetLensException(incompatible);
        }

        _ = verifyOnly;
        LogInfo(LogEvents.UpdateCheckCompleted, $"离线更新包校验完成：{Path.GetFileName(packagePath)}，文件 {fileCount}");
        return info;
    }

    /// <summary>读取更新设置。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<UpdateSettings> GetSettingsAsync(CancellationToken ct) => _states.LoadSettingsAsync(ct);

    /// <summary>保存更新设置（校验检查间隔与镜像 HTTPS 地址）。</summary>
    /// <param name="settings">设置。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task SaveSettingsAsync(UpdateSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ct.ThrowIfCancellationRequested();
        if (settings.CheckInterval <= TimeSpan.Zero || settings.CheckInterval > TimeSpan.FromDays(30))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "update.invalid_settings", "检查间隔必须在 0–30 天之间。"));
        }

        if (!string.IsNullOrWhiteSpace(settings.MirrorBaseUrl)
            && (!Uri.TryCreate(settings.MirrorBaseUrl, UriKind.Absolute, out var mirror) || mirror.Scheme != Uri.UriSchemeHttps))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "update.invalid_settings", "镜像地址必须是合法的 https URL。"));
        }

        await _states.SaveSettingsAsync(settings, ct).ConfigureAwait(false);
    }

    /// <summary>设置跳过的版本（<c>null</c> 清空）。</summary>
    /// <param name="version">版本文本（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task SetSkippedVersionAsync(string? version, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (version is not null && !SemanticVersion.TryParse(version, out _))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "update.invalid_version", $"版本格式非法：{version}。"));
        }

        var settings = await _states.LoadSettingsAsync(ct).ConfigureAwait(false);
        await _states.SaveSettingsAsync(settings with { SkippedVersion = version is null ? null : version.Trim() }, ct).ConfigureAwait(false);
    }

    /// <summary>是否存在 GitHub Token（只返回布尔值，不返回凭据内容）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> HasGitHubTokenAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_secrets is null)
        {
            return false;
        }

        var settings = await _states.LoadSettingsAsync(ct).ConfigureAwait(false);
        var key = string.IsNullOrWhiteSpace(settings.TokenSecretKey) ? DefaultTokenSecretKey : settings.TokenSecretKey;
        var value = await _secrets.GetAsync(key, ct).ConfigureAwait(false);
        return !string.IsNullOrEmpty(value);
    }

    /// <summary>设置或清除 GitHub Token（写入凭据存储；不写日志/状态）。</summary>
    /// <param name="token">Token（<c>null</c>/空白表示清除）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task SetGitHubTokenAsync(string? token, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_secrets is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "update.secret_store_unavailable", "凭据存储不可用：未注册 ISecretStore。"));
        }

        var settings = await _states.LoadSettingsAsync(ct).ConfigureAwait(false);
        var key = string.IsNullOrWhiteSpace(settings.TokenSecretKey) ? DefaultTokenSecretKey : settings.TokenSecretKey;
        if (string.IsNullOrWhiteSpace(token))
        {
            await _secrets.DeleteAsync(key, ct).ConfigureAwait(false);
            return;
        }

        await _secrets.SetAsync(key, token.Trim(), ct).ConfigureAwait(false);
    }

    /// <summary>订阅更新进度流（与传入的 <see cref="IProgress{T}"/> 并行；取消令牌结束时流结束）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<UpdateProgress> WatchProgressAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        while (true)
        {
            UpdateProgress item;
            try
            {
                item = await _progress.Reader.ReadAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                yield break;
            }
            catch (ChannelClosedException)
            {
                yield break;
            }

            yield return item;
        }
    }

    /// <summary>取消当前下载/应用操作（幂等）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task CancelAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _operationCts?.Cancel();
        }

        return Task.CompletedTask;
    }

    /// <summary>释放服务：取消进行中的操作并结束进度流。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_sync)
        {
            _operationCts?.Cancel();
            _operationCts?.Dispose();
            _operationCts = null;
        }

        _progress.Writer.TryComplete();
    }

    private async Task<ReleaseInfo> FetchLatestReleaseAsync(SemanticVersion currentVersion, UpdateSettings settings, CancellationToken ct)
    {
        var request = new UpdateCheckRequest(currentVersion, settings.Channel, RuntimeCapabilities.Current, RuntimeInformation.RuntimeIdentifier, ForceRefresh: false);
        try
        {
            var check = await _feed.GetLatestAsync(request, ct).ConfigureAwait(false);
            if (check.Latest is null)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "update.release_unavailable", "版本源未返回可用发布。"));
            }

            return check.Latest;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex) when (ex.Error.Code != "update.release_unavailable")
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "update.release_unavailable", $"无法获取候选发布：{ex.Error.Message}", Hint: ex.Error.Hint));
        }
    }

    private static UpdateApplyMode ResolveDefaultMode(ReleaseInfo release)
    {
        if (release.Manifest is not { } manifest || manifest.Components.Count == 0)
        {
            return UpdateApplyMode.Overwrite;
        }

        var allHotSwap = manifest.Components.All(static component => component.HotSwap is not (HotSwapMode.None or HotSwapMode.RestartRequired));
        return allHotSwap ? UpdateApplyMode.HotSwap : UpdateApplyMode.Partial;
    }

    private static Availability EvaluateAvailability(ReleaseInfo? latest, UpdateSettings settings, SemanticVersion current)
    {
        if (latest is null)
        {
            return new Availability(false, "版本源未返回发布", false);
        }

        if (latest.Version <= current)
        {
            return new Availability(false, $"已是最新版本（当前 {current}）", false);
        }

        if ((int)latest.Channel > (int)settings.Channel)
        {
            return new Availability(false, $"渠道不允许（发布 {latest.Channel}，设置 {settings.Channel}）", false);
        }

        if (latest.IsPrerelease && settings.Channel == ReleaseChannel.Stable)
        {
            return new Availability(false, "稳定渠道不接受预发布版本", false);
        }

        if (!string.IsNullOrWhiteSpace(settings.PinnedVersion)
            && !string.Equals(latest.Version.ToString(), settings.PinnedVersion.Trim(), StringComparison.Ordinal))
        {
            return new Availability(false, $"固定版本不匹配（{settings.PinnedVersion}）", false);
        }

        if (!string.IsNullOrWhiteSpace(settings.SkippedVersion)
            && string.Equals(latest.Version.ToString(), settings.SkippedVersion.Trim(), StringComparison.Ordinal))
        {
            return new Availability(false, "已跳过该版本", false);
        }

        if (latest.Manifest is { } manifest && !manifest.IsCompatibleWith(current))
        {
            return new Availability(false, $"最低宿主版本不满足（需要 ≥ {manifest.MinHostVersion}）", true);
        }

        return new Availability(true, null, false);
    }

    private UpdateEnvironmentSnapshot CaptureEnvironment()
    {
        if (_environmentProvider is not null)
        {
            try
            {
                return _environmentProvider();
            }
            catch (Exception ex)
            {
                LogWarn(LogEvents.UpdateEnvironmentBlocked, $"环境快照提供器异常，回退保守快照：{ex.GetType().Name}");
                ReportFault(FaultSeverity.Recoverable, "EnvironmentSnapshot", new ErrorInfo(ErrorKind.Internal, "update.environment_snapshot_failed", "环境快照获取失败。"));
            }
        }

        IReadOnlyList<string> loaded = _modules is null ? [] : [.. _modules.Loaded];
        return new UpdateEnvironmentSnapshot(
            IsCapturing: false,
            IsProxyRunning: false,
            HasPausedBreakpoints: false,
            HasPendingIntercepts: false,
            ActiveExports: 0,
            ActiveSessions: 0,
            FreeDiskBytes: ResolveFreeDiskBytes(),
            IsMeteredNetwork: false,
            IsElevated: false,
            LoadedModules: loaded);
    }

    private static long ResolveFreeDiskBytes()
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(AppContext.BaseDirectory));
            if (string.IsNullOrEmpty(root))
            {
                return 0;
            }

            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }

    private async Task<UpdateResult> TryLaunchUpdaterAsync(UpdatePlan plan, UpdateResult result, CancellationToken ct)
    {
        var stagingDirectory = Path.Combine(Path.GetTempPath(), "netlens-update");
        var request = new UpdaterApplyRequest(
            plan.PlanId,
            Path.Combine(stagingDirectory, $"{plan.PlanId:N}.plan.json"),
            AppContext.BaseDirectory,
            RestartExecutable: null,
            WaitProcessId: Environment.ProcessId,
            Relaunch: true,
            ElevateIfRequired: true,
            JournalPath: Path.Combine(stagingDirectory, $"{plan.PlanId:N}.journal"));
        try
        {
            var launched = await _launcher.LaunchAsync(request, ct).ConfigureAwait(false);
            if (launched.Launched)
            {
                return result with { RestartScheduled = true, FinalStage = UpdateStage.RestartPending };
            }

            var error = launched.Error ?? new ErrorInfo(ErrorKind.Unsupported, "update.updater_unavailable", "无法启动更新器安排重启。");
            LogError(LogEvents.UpdateApplyFailed, error.Message);
            ReportFault(FaultSeverity.Degraded, "LaunchUpdater", error);
            return result with { IsSuccess = false, FinalStage = UpdateStage.Deferred, RestartScheduled = false, Error = error };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var error = new ErrorInfo(ErrorKind.Internal, "update.launch_exception", $"启动更新器异常：{ex.GetType().Name}。");
            LogError(LogEvents.UpdateApplyFailed, error.Message);
            ReportFault(FaultSeverity.Degraded, "LaunchUpdater", error);
            return result with { IsSuccess = false, FinalStage = UpdateStage.Deferred, RestartScheduled = false, Error = error };
        }
    }

    private async Task SaveStateAfterApplyAsync(
        UpdateStateSnapshot before,
        UpdatePlan plan,
        UpdateResult result,
        bool restartRequired,
        bool restartScheduled,
        CancellationToken ct)
    {
        var stage = result.IsSuccess
            ? (restartRequired
                ? (restartScheduled ? UpdateStage.RestartPending : UpdateStage.Deferred)
                : UpdateStage.Completed)
            : result.FinalStage;
        var versions = new Dictionary<string, string>(before.ComponentVersions, StringComparer.Ordinal);
        if (result.IsSuccess && !restartRequired)
        {
            foreach (var component in result.Components)
            {
                if (component.Applied || component.HotSwapped)
                {
                    versions[component.ComponentId] = component.ToVersion ?? plan.TargetVersion.ToString();
                }
            }
        }

        var pending = result.IsSuccess && restartRequired;
        await _states.SaveAsync(before with
        {
            CurrentVersion = result.IsSuccess && !restartRequired ? plan.TargetVersion : before.CurrentVersion,
            Stage = stage,
            PendingPlanId = pending ? plan.PlanId : null,
            PendingVersion = pending ? plan.TargetVersion.ToString() : null,
            LastRollbackPointId = result.RollbackPointId ?? before.LastRollbackPointId,
            ComponentVersions = versions,
        }, ct).ConfigureAwait(false);
    }

    private CancellationTokenSource ReplaceOperation()
    {
        CancellationTokenSource? previous;
        CancellationTokenSource current;
        lock (_sync)
        {
            previous = _operationCts;
            current = new CancellationTokenSource();
            _operationCts = current;
        }

        previous?.Cancel();
        return current;
    }

    private void ClearOperation(CancellationTokenSource operation)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_operationCts, operation))
            {
                _operationCts = null;
            }
        }

        operation.Dispose();
    }

    private UpdatePlan GetPlan(Guid planId)
    {
        lock (_sync)
        {
            if (_plans.TryGetValue(planId, out var plan))
            {
                return plan;
            }
        }

        throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "update.plan_not_found", $"更新计划不存在：{planId}。"));
    }

    private void Publish(IProgress<UpdateProgress>? external, UpdateProgress progress)
    {
        _progress.Writer.TryWrite(progress);
        external?.Report(progress);
    }

    private void LogInfo(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, code, message));

    private void LogWarn(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, code, message));

    private void LogError(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, code, message));

    private void LogEnvironmentBlocked(UpdatePlan plan) =>
        LogWarn(LogEvents.UpdateEnvironmentBlocked, $"更新被环境阻塞：{DescribeBlockers(plan)}");

    private static string DescribeBlockers(UpdatePlan plan) =>
        plan.Blockers.Count == 0
            ? "无"
            : string.Join("；", plan.Blockers.Select(static blocker => $"{blocker.Code}({blocker.Message})"));

    private void ReportFault(FaultSeverity severity, string operation, ErrorInfo error) =>
        _faults?.Report(new FaultEvent(
            Guid.NewGuid(),
            _clock.UtcNow,
            severity,
            "update",
            operation,
            error,
            UserVisible: false,
            UserMessage: error.Message,
            TraceId: Guid.Empty));

    private sealed record Availability(bool IsAvailable, string? Reason, bool Incompatible);
}
