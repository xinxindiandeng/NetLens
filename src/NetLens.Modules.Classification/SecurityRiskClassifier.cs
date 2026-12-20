namespace NetLens.Modules.Classification;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>安全风险分类器（Order=50）：明文凭据、私钥材料、传统明文协议端口。</summary>
public sealed class SecurityRiskClassifier : IClassifier
{
    private readonly SecurityRuleOptions _options;

    /// <summary>构造风险分类器。</summary>
    public SecurityRiskClassifier(SecurityRuleOptions? options = null)
    {
        _options = options ?? new SecurityRuleOptions();
    }

    /// <inheritdoc />
    public string Id => "security-risk";

    /// <inheritdoc />
    public int Order => 50;

    /// <inheritdoc />
    public ValueTask<ClassificationContribution> ClassifyAsync(ClassificationInput input, CancellationToken ct)
    {
        var accumulator = new RiskAccumulator();
        var sample = input.PayloadSample.Span;
        if (!sample.IsEmpty)
        {
            var limit = Math.Min(sample.Length, Math.Max(0, _options.MaxScanBytes));
            var text = Encoding.Latin1.GetString(sample[..limit]);
            if (_options.DetectCredentials)
            {
                InspectCredentials(text, accumulator);
            }

            if (_options.DetectPii)
            {
                InspectSecrets(text, accumulator);
            }
        }

        InspectLegacyPort(input.Packet.FlowKey, accumulator);
        return ValueTask.FromResult(accumulator.ToContribution());
    }

    private static void InspectCredentials(string text, RiskAccumulator accumulator)
    {
        if (text.Contains("authorization:", StringComparison.OrdinalIgnoreCase))
        {
            accumulator.Raise(RiskLevel.High, RiskTags.CleartextCredentials, "载荷包含明文 Authorization 头");
            return;
        }

        if (text.Contains("password=", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("\"password\"", StringComparison.OrdinalIgnoreCase))
        {
            accumulator.Raise(RiskLevel.High, RiskTags.CleartextCredentials, "载荷包含明文口令字段");
        }
    }

    private static void InspectSecrets(string text, RiskAccumulator accumulator)
    {
        if (text.Contains("-----BEGIN ", StringComparison.Ordinal) && text.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
        {
            accumulator.Raise(RiskLevel.Critical, RiskTags.PrivateKeyMaterial, "载荷包含私钥材料");
        }
    }

    private static void InspectLegacyPort(FlowKey? flowKey, RiskAccumulator accumulator)
    {
        if (flowKey is not { } key || key.Transport != ProtocolId.Tcp)
        {
            return;
        }

        var port = ResolveServerPort(key);
        switch (port)
        {
            case 21:
                accumulator.Raise(RiskLevel.Medium, RiskTags.LegacyPlaintext, "FTP 明文协议（端口 21）");
                break;
            case 23:
                accumulator.Raise(RiskLevel.Medium, RiskTags.LegacyPlaintext, "Telnet 明文协议（端口 23）");
                break;
            case 25 or 110 or 143:
                accumulator.Raise(RiskLevel.Low, RiskTags.LegacyPlaintext, $"传统明文协议（端口 {port}）");
                break;
        }
    }

    private static int ResolveServerPort(FlowKey key) => key.DstPort <= key.SrcPort ? key.DstPort : key.SrcPort;

    private sealed class RiskAccumulator
    {
        private readonly List<string> _tags = [];
        private readonly List<string> _evidence = [];
        private RiskLevel _risk = RiskLevel.None;

        public void Raise(RiskLevel risk, string tag, string evidence)
        {
            if (risk > _risk)
            {
                _risk = risk;
            }

            if (!_tags.Contains(tag))
            {
                _tags.Add(tag);
            }

            _evidence.Add(evidence);
        }

        public ClassificationContribution ToContribution() =>
            _risk == RiskLevel.None
                ? ClassificationContribution.None
                : new ClassificationContribution(
                    Risk: _risk,
                    RiskTags: _tags,
                    Confidence: 0.8,
                    Evidence: string.Join("；", _evidence));
    }
}
