namespace NetLens.Services.Recapture;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;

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
        RecaptureCandidate? echoCandidate = null;
        foreach (var expectation in snapshot)
        {
            if (!expectation.IsActive(now) || expectation.SessionId != packet.SessionId)
            {
                continue;
            }

            // SenderEcho：发送器把改后帧当作 UDP 载荷发出，回抓到的线上包比改后帧多一层链路 / IP / UDP 头，
            // 载荷才是改后帧本身。故按「传输层载荷 + 载荷长度」构造候选，否则整帧指纹与长度都匹配不上。
            var effective = expectation.Policy == RecaptureMatchPolicy.SenderEcho
                ? echoCandidate ??= BuildEchoCandidate(packet, bytes, candidate)
                : candidate;
            if (!PreFilter(expectation, effective))
            {
                continue;
            }

            try
            {
                var match = _matcher.Match(expectation, [effective]);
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

    /// <summary>SenderEcho 候选：取帧的传输层载荷作为「被回显的改后帧」（长度与指纹都按载荷算）。</summary>
    private static RecaptureCandidate BuildEchoCandidate(PacketRecord packet, ReadOnlyMemory<byte> frame, RecaptureCandidate fallback)
    {
        if (!FrameLayout.TryParse(frame.Span, out var layout))
        {
            return fallback;
        }

        var payload = layout.Payload(frame.Span);
        if (payload.Length == 0)
        {
            return fallback;
        }

        return fallback with
        {
            TotalLength = payload.Length,
            Fingerprint = PayloadFingerprint.Compute(payload, 256),
        };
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
