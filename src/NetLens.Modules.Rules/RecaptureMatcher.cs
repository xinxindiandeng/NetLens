namespace NetLens.Modules.Rules;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>回抓候选匹配器（最小实现）：按策略可用信号加权归一，输出置信度与歧义标记。</summary>
public sealed class RecaptureMatcher : ILineageMatcher
{
    private readonly RecaptureMatchOptions _options;

    /// <summary>构造匹配器。</summary>
    /// <param name="options">匹配选项（可空）。</param>
    public RecaptureMatcher(RecaptureMatchOptions? options = null)
    {
        _options = options ?? new RecaptureMatchOptions();
    }

    /// <inheritdoc />
    public double Score(RecaptureExpectation expectation, RecaptureCandidate candidate, out IReadOnlyList<RecaptureSignal> signals)
    {
        ArgumentNullException.ThrowIfNull(expectation);
        ArgumentNullException.ThrowIfNull(candidate);
        var list = new List<RecaptureSignal>();
        if (expectation.Policy == RecaptureMatchPolicy.TokenFirst && !string.IsNullOrEmpty(expectation.CorrelationToken))
        {
            var equal = string.Equals(expectation.CorrelationToken, candidate.CorrelationToken, StringComparison.Ordinal);
            list.Add(new RecaptureSignal(RecaptureSignalKind.Token, equal ? 1d : 0d, _options.TokenWeight, "token"));
        }

        if (expectation.ExpectedFingerprint is { } expectedFingerprint)
        {
            list.Add(new RecaptureSignal(RecaptureSignalKind.Fingerprint, expectedFingerprint.Similarity(candidate.Fingerprint), _options.FingerprintWeight, "fingerprint"));
        }

        if (expectation.ExpectedFlowKey is { } expectedFlow)
        {
            var same = candidate.FlowKey is { } flow && flow.Canonicalize() == expectedFlow.Canonicalize();
            list.Add(new RecaptureSignal(RecaptureSignalKind.FlowMatch, same ? 1d : 0d, _options.FlowWeight, same ? "flow" : "flow-mismatch"));
        }
        else if (expectation.Policy == RecaptureMatchPolicy.SenderEcho)
        {
            list.Add(new RecaptureSignal(RecaptureSignalKind.FlowMatch, 1d, _options.FlowWeight, "flow-any"));
        }

        if (expectation.ExpectedDirection is { } expectedDirection)
        {
            var same = candidate.Direction == expectedDirection;
            list.Add(new RecaptureSignal(RecaptureSignalKind.DirectionMatch, same ? 1d : 0d, _options.DirectionWeight, same ? "direction" : "direction-mismatch"));
        }

        if (expectation.ExpectedLength > 0)
        {
            list.Add(new RecaptureSignal(RecaptureSignalKind.LengthMatch, LengthScore(expectation, candidate.TotalLength), _options.LengthWeight, "length"));
        }

        if (candidate.At >= expectation.NotBefore && candidate.At < expectation.ExpiresAt)
        {
            var elapsed = (candidate.At - expectation.NotBefore).TotalMilliseconds;
            var max = _options.EffectiveMaxLatency.TotalMilliseconds;
            var score = max <= 0 ? 1d : Math.Clamp(1d - (elapsed / max), 0d, 1d);
            list.Add(new RecaptureSignal(RecaptureSignalKind.TimeProximity, score, _options.TimeWeight, "time"));
        }

        if (expectation.Target == RecaptureTarget.ProxyExchange && candidate.ExchangeId.HasValue)
        {
            var score = expectation.OriginExchangeId is { } origin && candidate.ExchangeId == origin ? 1d : 0.5d;
            list.Add(new RecaptureSignal(RecaptureSignalKind.ExchangeContinuity, score, _options.ExchangeWeight, "exchange"));
        }

        var weightSum = 0d;
        var weighted = 0d;
        foreach (var signal in list)
        {
            weightSum += signal.Weight;
            weighted += signal.Weight * Math.Clamp(signal.Score, 0d, 1d);
        }

        signals = list;
        return weightSum <= 0 ? 0d : weighted / weightSum;
    }

    /// <inheritdoc />
    public RecaptureMatch? Match(RecaptureExpectation expectation, IReadOnlyList<RecaptureCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(expectation);
        ArgumentNullException.ThrowIfNull(candidates);
        var threshold = Math.Max(expectation.MinConfidence, _options.MinConfidence);
        var limit = Math.Max(1, _options.MaxCandidatesPerExpectation);
        var accepted = new List<(RecaptureCandidate Candidate, double Confidence, IReadOnlyList<RecaptureSignal> Signals)>();
        foreach (var candidate in candidates)
        {
            var score = Score(expectation, candidate, out var signals);
            if (score >= threshold)
            {
                accepted.Add((candidate, score, signals));
            }
        }

        if (accepted.Count == 0)
        {
            return null;
        }

        accepted.Sort((a, b) =>
        {
            var compare = b.Confidence.CompareTo(a.Confidence);
            return compare != 0 ? compare : a.Candidate.At.CompareTo(b.Candidate.At);
        });
        if (accepted.Count > limit)
        {
            accepted.RemoveRange(limit, accepted.Count - limit);
        }

        var top = accepted[0];
        var ambiguous = accepted.Count > 1 && top.Confidence - accepted[1].Confidence < _options.AmbiguityDelta;
        var latency = top.Candidate.At - expectation.NotBefore;
        if (latency < TimeSpan.Zero)
        {
            latency = TimeSpan.Zero;
        }

        var target = new ReCapturedRef(expectation.Target, top.Candidate.PacketId, top.Candidate.ExchangeId, top.Candidate.FlowId);
        return new RecaptureMatch(expectation.Id, target, top.Confidence, ambiguous, top.Signals, latency);
    }

    private static double LengthScore(RecaptureExpectation expectation, int length)
    {
        if (length == expectation.ExpectedLength)
        {
            return 1d;
        }

        var tolerance = expectation.LengthTolerance < 0 ? 0d : expectation.LengthTolerance;
        var allowed = (int)Math.Floor(expectation.ExpectedLength * tolerance);
        if (tolerance > 0 && allowed == 0 && expectation.ExpectedLength > 0)
        {
            allowed = 1;
        }

        var diff = Math.Abs(length - expectation.ExpectedLength);
        return allowed <= 0 || diff > allowed ? 0d : Math.Clamp(1d - (diff / (double)(allowed + 1)), 0d, 1d);
    }
}
