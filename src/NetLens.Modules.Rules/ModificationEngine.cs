namespace NetLens.Modules.Rules;

using System.Globalization;
using System.Net;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 改包引擎：规划 / 校验 / 干跑预览 / 按通道执行。
/// 已实现原始帧字节算子应用、协议修复器链（<see cref="ProtocolRepairerRegistry"/>：TLS/HTTP/1/HTTP/2/TCP/UDP/IPv4/IPv6），
/// 以及 <see cref="ModificationChannel.RawInterceptModify"/>、<see cref="ModificationChannel.SenderInject"/>、
/// <see cref="ModificationChannel.BreakpointResume"/>、<see cref="ModificationChannel.ProxyRewrite"/> 与
/// <see cref="ModificationChannel.ReplayResend"/> 全部执行通道；变长改包登记的 TCP 序号偏移经
/// <see cref="CompensateSequence"/>（共用 <see cref="Sequences"/>）补偿同连接后续包。
/// </summary>
public sealed class ModificationEngine : IModificationEngine
{
    private readonly IRawInterceptController? _interceptor;
    private readonly IPacketSender? _sender;
    private readonly IClock _clock;
    private readonly ProtocolRepairerRegistry _repairers;
    private readonly IBreakpointController? _breakpoints;
    private readonly IRewriteEngine? _rewrite;
    private readonly IReplayEngine? _replay;
    private readonly SequenceAdjustmentTable _sequences;
    private readonly TcpSequenceCompensator _compensator;

    /// <summary>构造改包引擎。</summary>
    /// <param name="interceptor">原始包拦截控制器（可空）。</param>
    /// <param name="sender">发送器（可空）。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="repairers">协议修复器链（可空；默认内置 TLS/HTTP/1/HTTP/2/TCP/UDP/IPv4/IPv6 修复器，共用 <paramref name="sequences"/>）。</param>
    /// <param name="breakpoints">断点控制器（可空；提供时支持 <see cref="ModificationChannel.BreakpointResume"/> 通道）。</param>
    /// <param name="rewrite">重写引擎（可空；提供时支持 <see cref="ModificationChannel.ProxyRewrite"/> 通道与 <see cref="ModificationChannel.ReplayResend"/> 的语义编辑）。</param>
    /// <param name="replay">重放引擎（可空；提供时支持 <see cref="ModificationChannel.ReplayResend"/> 通道）。</param>
    /// <param name="sequences">TCP 序号补偿表（可空；默认新建；组合根注入共享实例时与流表淘汰钩子联动）。</param>
    public ModificationEngine(
        IRawInterceptController? interceptor = null,
        IPacketSender? sender = null,
        IClock? clock = null,
        ProtocolRepairerRegistry? repairers = null,
        IBreakpointController? breakpoints = null,
        IRewriteEngine? rewrite = null,
        IReplayEngine? replay = null,
        SequenceAdjustmentTable? sequences = null)
    {
        _interceptor = interceptor;
        _sender = sender;
        _clock = clock ?? SystemClock.Instance;
        _sequences = sequences ?? new SequenceAdjustmentTable();
        _repairers = repairers ?? ProtocolRepairerRegistry.CreateDefault(_sequences);
        _breakpoints = breakpoints;
        _rewrite = rewrite;
        _replay = replay;
        _compensator = new TcpSequenceCompensator(_sequences, _clock);
    }

    /// <summary>TCP 序号补偿表（默认修复器链与 <see cref="CompensateSequence"/> 共用同一实例）。</summary>
    public SequenceAdjustmentTable Sequences => _sequences;

    /// <summary>同连接后续包 TCP 序号补偿器（共用 <see cref="Sequences"/>）。</summary>
    public TcpSequenceCompensator Compensator => _compensator;

    /// <summary>对同连接后续包应用序号/确认号补偿（主文档 §13.4.3；见 <see cref="TcpSequenceCompensator.Compensate"/>）。</summary>
    /// <param name="packet">后续包视图。</param>
    /// <param name="at">补偿时刻（可空；默认取引擎时钟）。</param>
    public SequenceCompensationResult CompensateSequence(RawPacketView packet, DateTimeOffset? at = null) =>
        _compensator.Compensate(packet, at);

    /// <inheritdoc />
    public ModificationPlan BuildPlan(ModificationPlanRequest request, DissectedPacket? dissected, RawPacketView? raw)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ops = ModificationOpResolver.ResolveOps(request, dissected);
        var repair = request.Repair ?? new RepairOptions();
        IReadOnlyList<long>? targets = request.SourcePacketId.HasValue ? [request.SourcePacketId.Value] : null;
        return new ModificationPlan(
            Guid.NewGuid(),
            null,
            request.SessionId,
            request.SourcePacketId,
            request.SourceExchangeId,
            request.Plane,
            request.Channel,
            ops,
            repair,
            targets,
            request.RuleId,
            request.SuggestedByInsightId,
            _clock.UtcNow,
            request.Notes,
            request.AppEdit);
    }

    /// <inheritdoc />
    public ModificationValidation Validate(ModificationPlan plan, RawPacketView? source)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var issues = ModificationOpValidator.Validate(plan, source);
        if (!IsValid(issues) || (source is null && plan.Plane != MutationPlane.Application))
        {
            return new ModificationValidation(false, issues, null, FirstErrorCode(issues));
        }

        var preview = Preview(plan, source);
        var all = new List<ModificationIssue>(issues);
        all.AddRange(preview.Issues);
        var valid = IsValid(all);
        return new ModificationValidation(valid, all, preview, valid ? null : FirstErrorCode(all));
    }

    /// <inheritdoc />
    public ModificationPreview Preview(ModificationPlan plan, RawPacketView? source)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Plane == MutationPlane.Application)
        {
            return BuildAppPreview(plan);
        }

        var original = source?.Frame.ToArray() ?? [];
        var (modified, issues, changes) = ModificationOpApplier.Apply(plan, source);
        var applied = new List<string>();
        if (IsValid(issues) && source is not null)
        {
            var top = FrameLayout.DetectTopProtocol(modified);
            var ranges = ModificationOpApplier.ChangedRanges(plan);
            var context = new RepairContext(
                source.Frame.Span,
                modified.AsSpan(),
                ranges,
                plan.Repair,
                top,
                source.FlowKey,
                source.Direction,
                _clock.UtcNow);
            var result = _repairers.Run(in context, issues);
            modified = result.Frame;
            issues = [.. result.Issues];
            applied = [.. result.Applied];
        }

        return BuildPreview(plan, original, modified, changes, issues, applied);
    }

    /// <inheritdoc />
    public async ValueTask<ModificationExecutionResult> ExecuteAsync(
        ModificationPlan plan,
        ModificationValidation validation,
        ModificationApplyContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();

        if (!validation.IsValid)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.validation_failed", "改包计划校验未通过，未提交任何修改。"));
        }

        if (plan.Channel == ModificationChannel.BreakpointResume)
        {
            return await ExecuteBreakpointAsync(plan, ctx, ct).ConfigureAwait(false);
        }

        if (plan.Channel == ModificationChannel.ProxyRewrite)
        {
            return await ExecuteRewriteAsync(plan, ctx, ct).ConfigureAwait(false);
        }

        if (plan.Channel == ModificationChannel.ReplayResend)
        {
            return await ExecuteReplayAsync(plan, ctx, ct).ConfigureAwait(false);
        }

        if (validation.Preview?.FramedBytes is not { } framedBytes)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.validation_failed", "改包计划校验未通过，未提交任何修改。"));
        }

        var bytes = framedBytes.ToArray();
        if (plan.Channel == ModificationChannel.RawInterceptModify)
        {
            return await ExecuteRawInterceptAsync(plan, ctx, bytes, ct).ConfigureAwait(false);
        }

        if (plan.Channel == ModificationChannel.SenderInject)
        {
            return await ExecuteSenderAsync(plan, ctx, bytes, ct).ConfigureAwait(false);
        }

        return Fail(
            ctx,
            plan,
            new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", $"通道 {plan.Channel} 未实现。"));
    }

    private async ValueTask<ModificationExecutionResult> ExecuteBreakpointAsync(
        ModificationPlan plan,
        ModificationApplyContext ctx,
        CancellationToken ct)
    {
        if (_breakpoints is null)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", "断点控制器不可用（需 IBreakpointController）。"));
        }

        if (ctx.BreakpointPauseId is not { } pauseId)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.breakpoint_missing", "缺少断点暂停 ID。"));
        }

        var pending = false;
        foreach (var session in _breakpoints.Active)
        {
            if (session.PauseId == pauseId)
            {
                pending = true;
                break;
            }
        }

        if (!pending)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.breakpoint_gone", "断点暂停已结束或超时，请重新命中断点后再改。"));
        }

        try
        {
            await _breakpoints.ResumeAsync(pauseId, plan.AppEdit, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            return Fail(ctx, plan, ex.Error);
        }

        return new ModificationExecutionResult(
            true,
            ctx.LineageId,
            plan.Id,
            plan.Channel,
            ModificationStage.Released,
            null,
            ctx.InterceptId,
            pauseId,
            null,
            null,
            _clock.UtcNow);
    }

    private async ValueTask<ModificationExecutionResult> ExecuteRewriteAsync(
        ModificationPlan plan,
        ModificationApplyContext ctx,
        CancellationToken ct)
    {
        if (_rewrite is null)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", "重写引擎不可用（需 IRewriteEngine）。"));
        }

        if (ctx.SourceExchange is not { } exchange)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.exchange_missing", "缺少源会话快照，无法执行代理重写。"));
        }

        if (plan.AppEdit is not { } edit || !ModificationAppEdit.HasContent(edit))
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.validation_failed", "应用平面计划缺少语义编辑。"));
        }

        var rule = BuildRewriteRule(plan, edit);
        var context = new HttpExchangeContext(exchange.ExchangeId, exchange.SessionId, exchange.FlowKey, exchange.Request, exchange.Response);
        RewriteOutcome outcome;
        try
        {
            outcome = await _rewrite.ApplyRuleAsync(context, rule, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            return Fail(ctx, plan, ex.Error);
        }

        if (outcome.Outcome == ActionOutcome.Blocked)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.rewrite_blocked", "重写规则阻断了该请求。"));
        }

        if (outcome.Outcome != ActionOutcome.Modified)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.rewrite_noop", "重写规则未产生任何变更。"));
        }

        return new ModificationExecutionResult(
            true,
            ctx.LineageId,
            plan.Id,
            plan.Channel,
            ModificationStage.Released,
            null,
            ctx.InterceptId,
            ctx.BreakpointPauseId,
            null,
            null,
            _clock.UtcNow,
            outcome.Request,
            outcome.Response);
    }

    private async ValueTask<ModificationExecutionResult> ExecuteReplayAsync(
        ModificationPlan plan,
        ModificationApplyContext ctx,
        CancellationToken ct)
    {
        if (_replay is null)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", "重放引擎不可用（需 IReplayEngine）。"));
        }

        if (ctx.SourceExchange is not { } exchange)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.exchange_missing", "缺少源会话快照，无法执行重放重发。"));
        }

        var request = exchange.Request;
        if (plan.AppEdit is { } edit && ModificationAppEdit.HasContent(edit))
        {
            if (_rewrite is null)
            {
                return Fail(ctx, plan, new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", "重写引擎不可用（需 IRewriteEngine 以应用语义编辑）。"));
            }

            var rule = BuildRewriteRule(plan, edit);
            var context = new HttpExchangeContext(exchange.ExchangeId, exchange.SessionId, exchange.FlowKey, exchange.Request, exchange.Response);
            RewriteOutcome outcome;
            try
            {
                outcome = await _rewrite.ApplyRuleAsync(context, rule, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (NetLensException ex)
            {
                return Fail(ctx, plan, ex.Error);
            }

            if (outcome.Outcome == ActionOutcome.Blocked)
            {
                return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.rewrite_blocked", "重写规则阻断了该请求。"));
            }

            if (outcome.Outcome == ActionOutcome.Modified && outcome.Request is not null)
            {
                request = outcome.Request;
            }
        }

        ReplayResendResult replay;
        try
        {
            replay = await _replay.ResendRequestAsync(
                new ReplayResendRequest(request, ctx.TargetEndpoint, ctx.ReplayOptions),
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            return Fail(ctx, plan, ex.Error);
        }

        if (!replay.IsSuccess)
        {
            return Fail(ctx, plan, replay.Error ?? new ErrorInfo(ErrorKind.Network, "mod.replay_failed", "重放重发失败。"));
        }

        return new ModificationExecutionResult(
            true,
            ctx.LineageId,
            plan.Id,
            plan.Channel,
            ModificationStage.Sent,
            null,
            ctx.InterceptId,
            ctx.BreakpointPauseId,
            replay.Send,
            null,
            _clock.UtcNow,
            request,
            null,
            replay.Summary);
    }

    private static RuleDefinition BuildRewriteRule(ModificationPlan plan, BreakpointEdit edit)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (edit.Method is not null)
        {
            parameters["method"] = edit.Method;
        }

        if (edit.Url is not null)
        {
            parameters["url"] = edit.Url;
        }

        if (edit.Headers is not null)
        {
            var headers = ParseHeaderLines(edit.Headers);
            if (headers.Count > 0)
            {
                parameters["headers"] = headers;
            }
        }

        if (edit.Body is not null)
        {
            parameters["body"] = edit.Body;
        }

        return new RuleDefinition
        {
            Id = plan.Id,
            Name = $"modification:{plan.Id:N}",
            Enabled = true,
            Priority = int.MinValue,
            Scope = RuleScope.AppPlane,
            Phase = RulePhase.Request,
            Condition = new RuleCondition(),
            Actions = [new ActionDescriptor(RewriteActions.RewriteRequestType, JsonSerializer.SerializeToElement(parameters))],
            ContinueAfterMatch = false,
            Tags = ["modification", "one-shot"],
        };
    }

    private static Dictionary<string, string> ParseHeaderLines(string text)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var name = line[..colon].Trim();
            if (name.Length == 0)
            {
                continue;
            }

            headers[name] = line[(colon + 1)..].Trim();
        }

        return headers;
    }

    private async ValueTask<ModificationExecutionResult> ExecuteRawInterceptAsync(
        ModificationPlan plan,
        ModificationApplyContext ctx,
        byte[] bytes,
        CancellationToken ct)
    {
        if (_interceptor is null || !_interceptor.IsSupported)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", "当前环境不支持原始包拦截修改。"));
        }

        if (ctx.InterceptId is not { } interceptId)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.intercept_missing", "缺少原始包拦截 ID。"));
        }

        var pending = false;
        foreach (var item in _interceptor.Pending)
        {
            if (item.Id == interceptId)
            {
                pending = true;
                break;
            }
        }

        if (!pending)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Validation, "mod.intercept_gone", "拦截项已超时或被驱逐，请重新捕获后再改。"));
        }

        try
        {
            await _interceptor.SubmitDecisionAsync(
                interceptId,
                new RawInterceptDecision(RawInterceptVerdict.Modify, bytes),
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            return Fail(ctx, plan, ex.Error);
        }

        return new ModificationExecutionResult(
            true,
            ctx.LineageId,
            plan.Id,
            plan.Channel,
            ModificationStage.Released,
            bytes,
            interceptId,
            ctx.BreakpointPauseId,
            null,
            null,
            _clock.UtcNow);
    }

    private async ValueTask<ModificationExecutionResult> ExecuteSenderAsync(
        ModificationPlan plan,
        ModificationApplyContext ctx,
        byte[] bytes,
        CancellationToken ct)
    {
        if (_sender is null || ctx.TargetEndpoint is not { } target)
        {
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", "发送器或目标端点不可用。"));
        }

        var sendPlan = new SendPlan(
            $"modification:{plan.Id:N}",
            SendTransport.Udp,
            new Endpoint(IPAddress.Any, 0),
            target,
            bytes,
            1,
            default,
            false,
            plan.Id);
        var send = await _sender.SendAsync(sendPlan, ct).ConfigureAwait(false);
        if (!send.IsSuccess || send.Value is null || !send.Value.IsSuccess)
        {
            var message = send.Error?.Message ?? send.Value?.Error?.Message ?? "发送失败。";
            return Fail(ctx, plan, new ErrorInfo(ErrorKind.Network, "mod.send_failed", message));
        }

        return new ModificationExecutionResult(
            true,
            ctx.LineageId,
            plan.Id,
            plan.Channel,
            ModificationStage.Sent,
            bytes,
            ctx.InterceptId,
            ctx.BreakpointPauseId,
            send.Value,
            null,
            _clock.UtcNow);
    }

    private static ModificationPreview BuildAppPreview(ModificationPlan plan)
    {
        var issues = new List<ModificationIssue>();
        if (plan.AppEdit is null)
        {
            if (plan.Channel != ModificationChannel.ReplayResend)
            {
                issues.Add(new ModificationIssue(
                    ModificationIssueSeverity.Error,
                    "MOD.APP_EDIT_MISSING",
                    "应用平面计划缺少语义编辑。",
                    Hint: "提供 BreakpointEdit（Method/Url/Headers/Body 至少一项）。"));
            }
        }
        else if (!ModificationAppEdit.HasContent(plan.AppEdit))
        {
            issues.Add(new ModificationIssue(
                ModificationIssueSeverity.Error,
                "MOD.EMPTY_RESULT",
                "应用平面语义编辑为空。",
                Hint: "至少修改 Method/Url/Headers/Body 之一。"));
        }

        var summary = plan.Channel == ModificationChannel.ReplayResend && plan.AppEdit is null
            ? "replay resend: original request"
            : ModificationAppEdit.Describe(plan.AppEdit);
        return new ModificationPreview(
            0,
            0,
            0,
            ModificationAppEdit.ToFieldChanges(plan.AppEdit),
            null,
            null,
            default,
            issues,
            [],
            summary);
    }

    private static ModificationPreview BuildPreview(
        ModificationPlan plan,
        byte[] original,
        byte[] modified,
        List<FieldChange> changes,
        List<ModificationIssue> issues,
        List<string> applied)
    {
        var delta = modified.Length - original.Length;
        if (Math.Abs(delta) > plan.Repair.MaxLengthDelta)
        {
            issues.Add(new ModificationIssue(
                ModificationIssueSeverity.Error,
                "MOD.LENGTH_DELTA_EXCEEDED",
                "Length delta exceeds MaxLengthDelta."));
        }

        var fingerprint = PayloadFingerprint.Compute(modified, 256);
        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"length {original.Length} -> {modified.Length} (delta {delta}), ops {plan.ResolvedOps.Count}");
        return new ModificationPreview(
            original.Length,
            modified.Length,
            delta,
            changes,
            modified,
            modified,
            fingerprint,
            issues,
            applied,
            summary);
    }

    private ModificationExecutionResult Fail(ModificationApplyContext ctx, ModificationPlan plan, ErrorInfo error) =>
        new(
            false,
            ctx.LineageId,
            plan.Id,
            plan.Channel,
            ModificationStage.Failed,
            null,
            ctx.InterceptId,
            ctx.BreakpointPauseId,
            null,
            error,
            _clock.UtcNow);

    private static bool IsValid(List<ModificationIssue> issues)
    {
        foreach (var issue in issues)
        {
            if (issue.Severity is ModificationIssueSeverity.Error or ModificationIssueSeverity.Blocker)
            {
                return false;
            }
        }

        return true;
    }

    private static string FirstErrorCode(List<ModificationIssue> issues)
    {
        foreach (var issue in issues)
        {
            if (issue.Severity is ModificationIssueSeverity.Error or ModificationIssueSeverity.Blocker)
            {
                return issue.Code;
            }
        }

        return "MOD.VALIDATION_FAILED";
    }
}
