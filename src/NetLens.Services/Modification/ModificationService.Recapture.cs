namespace NetLens.Services.Modification;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class ModificationService
{
    private async Task TryArmRecaptureAsync(
        ModificationPlan plan,
        Guid lineageId,
        long sessionId,
        RawPacketView? raw,
        ModificationPreview? preview,
        ModificationExecutionOptions options,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var expectation = BuildExpectation(plan, lineageId, sessionId, raw, preview, options, now);
        try
        {
            await _correlator.ArmWatchAsync(expectation, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            ReportFault(FaultSeverity.Recoverable, "ArmRecapture", ex.Error);
        }
    }

    private static RecaptureExpectation BuildExpectation(
        ModificationPlan plan,
        Guid lineageId,
        long sessionId,
        RawPacketView? raw,
        ModificationPreview? preview,
        ModificationExecutionOptions options,
        DateTimeOffset now)
    {
        var window = options.RecaptureWindow ?? TimeSpan.FromSeconds(30);
        var target = plan.Plane == MutationPlane.Application
            ? RecaptureTarget.ProxyExchange
            : RecaptureTarget.ModifiedPacket;
        if (plan.Channel == ModificationChannel.SenderInject)
        {
            target = RecaptureTarget.ModifiedPacket;
        }

        PacketDirection? direction = null;
        if (raw is not null && raw.Direction != PacketDirection.Unknown)
        {
            direction = raw.Direction;
        }

        var policy = plan.Channel == ModificationChannel.SenderInject
            ? RecaptureMatchPolicy.SenderEcho
            : plan.Channel == ModificationChannel.ReplayResend
                ? RecaptureMatchPolicy.FlowAndWindow
                : plan.Plane == MutationPlane.Application
                    ? RecaptureMatchPolicy.TokenFirst
                    : RecaptureMatchPolicy.StrictFingerprint;
        PayloadFingerprint? original = raw is null ? null : PayloadFingerprint.Compute(raw.Frame.Span, 256);
        PayloadFingerprint? expected = preview?.FramedBytes is not null ? preview.Fingerprint : null;
        return new RecaptureExpectation(
            Guid.NewGuid(),
            lineageId,
            sessionId,
            plan.Plane,
            plan.Channel,
            target,
            plan.SourcePacketId,
            plan.SourceExchangeId,
            raw?.FlowKey,
            direction,
            expected,
            original,
            preview?.ModifiedLength ?? 0,
            0.05,
            now,
            now + window,
            policy,
            null,
            0.62,
            1);
    }
}
