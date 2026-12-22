namespace NetLens.Services.Recapture;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class RecaptureCorrelationService
{
    /// <summary>原始包热路径匹配：读取包、预筛、调用匹配器、命中后写轨迹；未命中或异常返回 null（不阻塞主链）。</summary>
    public async ValueTask<RecaptureLink?> TryCorrelateAsync(long packetId, CancellationToken ct = default)
    {
        if (packetId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "recapture.invalid_packet", "Packet id must be positive."));
        }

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
        var packet = await _sessions.GetPacketAsync(packetId, ct).ConfigureAwait(false);
        if (packet is null)
        {
            return null;
        }

        var bytes = packet.Buffer is { } buffer ? buffer.Memory : ReadOnlyMemory<byte>.Empty;
        var at = packet.Timestamp == default ? now : packet.Timestamp;
        var candidate = new RecaptureCandidate(
            packetId,
            null,
            packet.FlowId,
            packet.FlowKey,
            packet.Direction,
            at,
            packet.CapturedLength,
            PayloadFingerprint.Compute(bytes.Span, 256),
            null,
            packet.AppProtocol.ToString(),
            null);
        foreach (var expectation in snapshot)
        {
            if (!expectation.IsActive(now) || expectation.SessionId != packet.SessionId)
            {
                continue;
            }

            if (!PreFilter(expectation, candidate))
            {
                continue;
            }

            try
            {
                var match = _matcher.Match(expectation, [candidate]);
                if (match is not null)
                {
                    return await CompleteMatchAsync(expectation, match, null, ct).ConfigureAwait(false);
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
                    $"Recapture match skipped: packet={packetId} error={ex.GetType().Name}"));
            }
        }

        return null;
    }

    private static bool PreFilter(RecaptureExpectation expectation, RecaptureCandidate candidate)
    {
        if (expectation.Policy != RecaptureMatchPolicy.SenderEcho && expectation.ExpectedFlowKey is { } flowKey)
        {
            if (candidate.FlowKey is not { } candidateFlow || candidateFlow.Canonicalize() != flowKey.Canonicalize())
            {
                return false;
            }
        }

        if (expectation.ExpectedDirection is { } direction && candidate.Direction != direction)
        {
            return false;
        }

        if (expectation.ExpectedLength > 0 && !LengthInTolerance(expectation, candidate.TotalLength))
        {
            return false;
        }

        return true;
    }

    private static bool LengthInTolerance(RecaptureExpectation expectation, int length)
    {
        if (length == expectation.ExpectedLength)
        {
            return true;
        }

        var tolerance = expectation.LengthTolerance < 0 ? 0d : expectation.LengthTolerance;
        var allowed = (int)Math.Floor(expectation.ExpectedLength * tolerance);
        if (tolerance > 0 && allowed == 0 && expectation.ExpectedLength > 0)
        {
            allowed = 1;
        }

        return Math.Abs(length - expectation.ExpectedLength) <= allowed;
    }
}
