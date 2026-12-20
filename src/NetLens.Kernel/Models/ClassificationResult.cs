namespace NetLens.Kernel.Models;

/// <summary>流量分类结果（不可变）。</summary>
public sealed record ClassificationResult(
    string PrimaryCategory,
    IReadOnlyList<string> Categories,
    string? ContentType,
    ProtocolId Protocol,
    RiskLevel Risk,
    IReadOnlyList<string> RiskTags,
    double Confidence,
    IReadOnlyList<ClassificationEvidence> Evidence,
    IReadOnlyList<string> UserTags,
    ClassificationSource Source)
{
    /// <summary>空分类结果（未知类别、无风险）。</summary>
    public static ClassificationResult Unknown { get; } = new(
        "unknown",
        Array.Empty<string>(),
        null,
        ProtocolId.Unknown,
        RiskLevel.None,
        Array.Empty<string>(),
        0,
        Array.Empty<ClassificationEvidence>(),
        Array.Empty<string>(),
        ClassificationSource.Heuristic);
}
