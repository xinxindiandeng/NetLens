namespace NetLens.Services.Recapture;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class RecaptureCorrelationService
{
    public async ValueTask<RecaptureLink?> TryCorrelateExchangeAsync(Exchange exchange, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        ct.ThrowIfCancellationRequested();
        RecaptureExpectation[] snapshot;
        lock (_gate)
        {
            if (_watches.Count == 0)
            {
                return null;
            }

            snapshot = _watches.ToArray();
        }

        var now = _clock.UtcNow;
        var body = exchange.Request.Body.Raw;
        var at = exchange.Timing.StartedAt == default ? now : exchange.Timing.StartedAt;
        var summary = exchange.Request.Method + " " + exchange.Request.Path;
        var candidate = new RecaptureCandidate(
            null,
            exchange.Id > 0 ? exchange.Id : null,
            exchange.FlowId > 0 ? exchange.FlowId : null,
            null,
            PacketDirection.Outbound,
            at,
            body.Length,
            PayloadFingerprint.Compute(body.Span, 256),
            null,
            exchange.Protocol,
            summary);
        foreach (var expectation in snapshot)
        {
            if (!expectation.IsActive(now))
            {
                continue;
            }

            if (expectation.Plane != MutationPlane.Application && expectation.Target != RecaptureTarget.ProxyExchange)
            {
                continue;
            }

            try
            {
                var match = _matcher.Match(expectation, [candidate]);
                if (match is not null)
                {
                    return await CompleteMatchAsync(expectation, match, exchange, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is NetLensException or ArgumentException or InvalidOperationException)
            {
                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Debug,
                    Category,
                    LogEvents.RecaptureMatchSkipped,
                    $"Recapture match skipped: exchange={exchange.Id} error={ex.GetType().Name}"));
            }
        }

        return null;
    }
}
