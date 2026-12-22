namespace NetLens.Modules.Rules;

using System.Net;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 改包引擎（最小实现）：规划 / 校验 / 干跑预览 / 按通道执行。
/// 已实现原始帧字节算子应用、<see cref="ModificationChannel.RawInterceptModify"/> 与 <see cref="ModificationChannel.SenderInject"/>；
/// 应用平面断点语义编辑 / 重写 / 重放通道与协议修复器链未实现，按结构化 <see cref="ErrorKind.Unsupported"/> 返回。
/// </summary>
public sealed class ModificationEngine : IModificationEngine
{
    private readonly IRawInterceptController? _interceptor;
    private readonly IPacketSender? _sender;
    private readonly IClock _clock;

    /// <summary>构造改包引擎。</summary>
    /// <param name="interceptor">原始包拦截控制器（可空）。</param>
    /// <param name="sender">发送器（可空）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public ModificationEngine(
        IRawInterceptController? interceptor = null,
        IPacketSender? sender = null,
        IClock? clock = null)
    {
        _interceptor = interceptor;
        _sender = sender;
        _clock = clock ?? SystemClock.Instance;
    }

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
            request.Notes);
    }

    /// <inheritdoc />
    public ModificationValidation Validate(ModificationPlan plan, RawPacketView? source)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var issues = ModificationOpValidator.Validate(plan, source);
        if (!IsValid(issues) || source is null)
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
        return ModificationOpApplier.Preview(plan, source);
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

        if (!validation.IsValid || validation.Preview?.FramedBytes is not { } framedBytes)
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
            new ErrorInfo(ErrorKind.Unsupported, "mod.channel_unavailable", $"通道 {plan.Channel} 未实现（需代理重写/断点语义编辑/重放组件）。"));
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
