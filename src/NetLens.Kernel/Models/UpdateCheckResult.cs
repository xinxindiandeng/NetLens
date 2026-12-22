namespace NetLens.Kernel.Models;

/// <summary>更新检查结果模型（主文档 §3.8.2）。</summary>
/// <param name="Latest">最新可用发布（可空）。</param>
/// <param name="IsUpdateAvailable">是否有可用更新。</param>
/// <param name="IsCached">是否来自缓存。</param>
/// <param name="RateLimited">是否被版本源限流。</param>
/// <param name="CheckedAt">检查时间。</param>
/// <param name="Source">版本源标识。</param>
public sealed record UpdateCheckResult(
    ReleaseInfo? Latest,
    bool IsUpdateAvailable,
    bool IsCached,
    bool RateLimited,
    DateTimeOffset CheckedAt,
    string Source);
