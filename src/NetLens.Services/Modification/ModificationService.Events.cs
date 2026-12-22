namespace NetLens.Services.Modification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class ModificationService
{
    private async ValueTask AppendNodeSafeAsync(LineageNode node, CancellationToken ct)
    {
        try
        {
            await _lineage.AppendNodeAsync(node, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailed("AppendNode", ex);
        }
    }

    private async ValueTask UpdateStateSafeAsync(Guid lineageId, ModificationStage state, CancellationToken ct)
    {
        try
        {
            await _lineage.UpdateStateAsync(lineageId, state, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailed("UpdateState", ex);
        }
    }

    private async ValueTask SaveModificationSafeAsync(ModificationRecord record, CancellationToken ct)
    {
        try
        {
            await _lineage.SaveModificationAsync(record, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailed("SaveModification", ex);
        }
    }

    private async ValueTask PublishStageAsync(
        Guid lineageId,
        Guid planId,
        ModificationStage stage,
        ErrorInfo? error,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var evt = new ModificationStageChangedEvent(lineageId, planId, stage, error, now);
        try
        {
            await _events.PublishAsync(evt, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or InvalidOperationException)
        {
            _log.Write(new LogEntry(now, LogLevel.Warn, Category, LogEvents.ModificationExecuted, $"Stage event publish failed: {ex.GetType().Name}"));
        }

        var handlers = ModificationStageChanged;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<ModificationStageChangedEvent>)handler)(evt);
            }
            catch (Exception ex)
            {
                _log.Write(new LogEntry(now, LogLevel.Warn, Category, LogEvents.ModificationExecuted, $"Stage subscriber failed: {ex.GetType().Name}"));
            }
        }
    }

    private void LogPersistFailed(string operation, Exception ex)
    {
        var error = ex is NetLensException nle
            ? nle.Error
            : new ErrorInfo(ErrorKind.Storage, "lineage.persist_failed", ex.Message);
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Warn,
            Category,
            LogEvents.LineagePersistFailed,
            $"Lineage persist failed: {operation} {error.Code}"));
        ReportFault(FaultSeverity.Recoverable, operation, error);
    }

    private void ReportFault(FaultSeverity severity, string operation, ErrorInfo error)
    {
        _faults?.Report(new FaultEvent(
            Guid.NewGuid(),
            _clock.UtcNow,
            severity,
            "modification",
            operation,
            error,
            UserVisible: false,
            error.Message,
            Guid.Empty));
    }
}
