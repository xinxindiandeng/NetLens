namespace NetLens.Services.Modification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class ModificationService
{
    /// <summary>执行改包：校验 → 干跑或按通道提交 → 轨迹落库 → 登记回抓期望。</summary>
    public async Task<ModificationExecutionResult> ExecuteAsync(
        ModificationPlan plan,
        ModificationExecutionOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        var now = _clock.UtcNow;
        if (options.RecaptureWindow is { } window &&
            (window < TimeSpan.FromSeconds(3) || window > TimeSpan.FromSeconds(120)))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "mod.invalid_recapture_window", "Recapture window must be between 3 and 120 seconds."));
        }

        var lineageId = plan.LineageId ?? await EnsurePlanLineageAsync(plan, ct).ConfigureAwait(false);
        if (plan.LineageId is null)
        {
            plan = plan with { LineageId = lineageId };
        }

        var loaded = await LoadPacketAsync(plan.SourcePacketId, ct).ConfigureAwait(false);
        var raw = loaded?.View;
        var sessionId = plan.SessionId ?? loaded?.Packet.SessionId ?? 0;
        var validation = _engine.Validate(plan, raw);
        LogValidation(plan, validation);
        if (!validation.IsValid)
        {
            await TryRollbackBreakpointAsync(plan, options).ConfigureAwait(false);
            var validationError = new ErrorInfo(ErrorKind.Validation, "mod.validation_failed", "Modification plan validation failed.");
            return await FailAsync(plan, lineageId, options, validationError, now, ct).ConfigureAwait(false);
        }

        if (options.DryRun)
        {
            _log.Write(new LogEntry(
                now,
                LogLevel.Info,
                Category,
                LogEvents.ModificationPreviewCompleted,
                $"Modification preview completed: {plan.Id} delta={validation.Preview?.LengthDelta ?? 0}"));
            return new ModificationExecutionResult(
                true,
                lineageId,
                plan.Id,
                plan.Channel,
                ModificationStage.Validated,
                validation.Preview?.FramedBytes,
                options.InterceptId,
                options.BreakpointPauseId,
                null,
                null,
                now);
        }

        var ctx = new ModificationApplyContext(
            lineageId,
            sessionId,
            options.InterceptId,
            options.BreakpointPauseId,
            raw,
            options.SourceExchange,
            null,
            null,
            options.TargetEndpoint,
            options.Replay);
        ModificationExecutionResult result;
        try
        {
            result = await _engine.ExecuteAsync(plan, validation, ctx, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            result = FailedResult(plan, lineageId, options, ex.Error, now);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            result = FailedResult(plan, lineageId, options, new ErrorInfo(ErrorKind.Internal, "mod.execution_exception", ex.Message), now);
        }

        result = result with { LineageId = lineageId, PlanId = plan.Id, Channel = plan.Channel };
        if (!result.IsSuccess)
        {
            await TryRollbackBreakpointAsync(plan, options).ConfigureAwait(false);
            var error = result.Error ?? new ErrorInfo(ErrorKind.Internal, "mod.execution_failed", "Modification execution failed.");
            _log.Write(new LogEntry(
                now,
                LogLevel.Error,
                Category,
                LogEvents.ModificationExecutionFailed,
                $"Modification execution failed: {plan.Id} channel={plan.Channel} code={error.Code}"));
            ReportFault(FaultSeverity.Recoverable, "ExecuteAsync", error);
            return await FailAsync(plan, lineageId, options, error, now, ct).ConfigureAwait(false);
        }

        var stage = plan.Channel is ModificationChannel.SenderInject or ModificationChannel.ReplayResend
            ? ModificationStage.Sent
            : ModificationStage.Released;
        await PersistSuccessAsync(plan, lineageId, validation.Preview, result, stage, now, ct).ConfigureAwait(false);
        if (options.ArmRecapture)
        {
            await TryArmRecaptureAsync(plan, lineageId, sessionId, raw, validation.Preview, options, now, ct).ConfigureAwait(false);
        }

        _log.Write(new LogEntry(
            now,
            LogLevel.Info,
            Category,
            LogEvents.ModificationExecuted,
            $"Modification executed: {plan.Id} channel={plan.Channel} stage={stage}"));
        await PublishStageAsync(lineageId, plan.Id, stage, null, now, ct).ConfigureAwait(false);
        return result with { Stage = stage };
    }
}
