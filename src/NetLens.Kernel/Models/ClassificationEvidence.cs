namespace NetLens.Kernel.Models;

/// <summary>单条分类证据（来自某个分类器）。</summary>
public sealed record ClassificationEvidence(
    string ClassifierId,
    string Summary,
    double Confidence);
