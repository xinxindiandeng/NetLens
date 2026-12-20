namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>单个分类器对分类结果的贡献（管线按 Order 聚合）。</summary>
public sealed record ClassificationContribution(
    string? Category = null,
    string? ContentType = null,
    RiskLevel? Risk = null,
    IReadOnlyList<string>? RiskTags = null,
    double Confidence = 0.5,
    string? Evidence = null)
{
    /// <summary>无贡献。</summary>
    public static ClassificationContribution None { get; } = new();
}
