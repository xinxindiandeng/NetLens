namespace NetLens.Kernel.Models;

/// <summary>密钥加载结果（不含密钥内容；主文档 §3.6.4）。</summary>
/// <param name="Loaded">成功加载条数。</param>
/// <param name="Skipped">跳过条数。</param>
/// <param name="Warnings">告警说明（不含密钥）。</param>
public sealed record KeyLoadResult(
    int Loaded,
    int Skipped,
    IReadOnlyList<string> Warnings);
