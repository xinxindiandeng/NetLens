namespace NetLens.Services.Modification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class ModificationService
{
    private async Task<(RawPacketView View, PacketRecord Packet)?> LoadPacketAsync(long? packetId, CancellationToken ct)
    {
        if (packetId is not { } id || id <= 0)
        {
            return null;
        }

        var packet = await _sessions.GetPacketAsync(id, ct).ConfigureAwait(false);
        if (packet is null)
        {
            return null;
        }

        var frame = packet.Buffer is { } buffer ? buffer.Memory : ReadOnlyMemory<byte>.Empty;
        return (new RawPacketView(frame, packet.FlowKey, packet.Direction, packet.Id, packet.Timestamp), packet);
    }

    private void LogValidation(ModificationPlan plan, ModificationValidation validation)
    {
        var now = _clock.UtcNow;
        if (validation.IsValid)
        {
            _log.Write(new LogEntry(
                now,
                LogLevel.Info,
                Category,
                LogEvents.ModificationPreviewCompleted,
                $"Modification preview completed: {plan.Id} delta={validation.Preview?.LengthDelta ?? 0}"));
            return;
        }

        _log.Write(new LogEntry(
            now,
            LogLevel.Warn,
            Category,
            LogEvents.ModificationValidationFailed,
            $"Modification validation failed: {plan.Id} issues={validation.Issues.Count} code={validation.FailureCode}"));
        foreach (var issue in validation.Issues)
        {
            if (issue.RepairerId is null)
            {
                continue;
            }

            _log.Write(new LogEntry(
                now,
                LogLevel.Error,
                Category,
                LogEvents.ModificationRepairFailed,
                $"Modification repair failed: {plan.Id} code={issue.Code}"));
            break;
        }
    }

    /// <summary>
    /// 断点通道失败回滚（主文档 §13.5.4）：执行前失败时以原样放行（<c>ResumeAsync(pauseId, null)</c>）结束暂停，避免上游挂死；
    /// 暂停已不存在时忽略。
    /// </summary>
    private async Task TryRollbackBreakpointAsync(ModificationPlan plan, ModificationExecutionOptions options)
    {
        if (plan.Channel != ModificationChannel.BreakpointResume
            || options.BreakpointPauseId is not { } pauseId
            || _breakpoints is null)
        {
            return;
        }

        try
        {
            await _breakpoints.ResumeAsync(pauseId, null, CancellationToken.None).ConfigureAwait(false);
        }
        catch (NetLensException ex)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Warn,
                Category,
                LogEvents.ModificationExecutionFailed,
                $"Breakpoint rollback skipped: {pauseId} code={ex.Error.Code}"));
        }
    }

    private static ModificationExecutionResult FailedResult(
        ModificationPlan plan,
        Guid lineageId,
        ModificationExecutionOptions options,
        ErrorInfo error,
        DateTimeOffset now) =>
        new(
            false,
            lineageId,
            plan.Id,
            plan.Channel,
            ModificationStage.Failed,
            null,
            options.InterceptId,
            options.BreakpointPauseId,
            null,
            error,
            now);

    private async Task<ModificationExecutionResult> FailAsync(
        ModificationPlan plan,
        Guid lineageId,
        ModificationExecutionOptions options,
        ErrorInfo error,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var node = new LineageNode(
            0,
            lineageId,
            LineageNodeKind.Failed,
            ModificationStage.Failed,
            now,
            plan.SourcePacketId,
            plan.SourceExchangeId,
            null,
            null,
            plan.Plane,
            plan.Channel,
            "改包失败",
            error.Message,
            plan.Id.ToString("N"));
        await AppendNodeSafeAsync(node, ct).ConfigureAwait(false);
        await UpdateStateSafeAsync(lineageId, ModificationStage.Failed, ct).ConfigureAwait(false);
        await PublishStageAsync(lineageId, plan.Id, ModificationStage.Failed, error, now, ct).ConfigureAwait(false);
        return FailedResult(plan, lineageId, options, error, now);
    }
}
