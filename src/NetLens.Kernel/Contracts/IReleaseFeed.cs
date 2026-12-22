namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>版本源（GitHub/镜像/离线；主文档 §3.8.2）。</summary>
public interface IReleaseFeed
{
    /// <summary>版本源标识。</summary>
    string Id { get; }

    /// <summary>获取最新发布与更新检查结果。</summary>
    /// <param name="request">检查请求。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateCheckResult> GetLatestAsync(UpdateCheckRequest request, CancellationToken ct);

    /// <summary>获取指定版本的发布信息（不存在返回 <c>null</c>）。</summary>
    /// <param name="version">目标版本。</param>
    /// <param name="ct">取消令牌。</param>
    Task<ReleaseInfo?> GetReleaseAsync(SemanticVersion version, CancellationToken ct);

    /// <summary>列举渠道下的发布。</summary>
    /// <param name="channel">发布渠道。</param>
    /// <param name="max">最大条数。</param>
    /// <param name="ct">取消令牌。</param>
    IAsyncEnumerable<ReleaseInfo> ListReleasesAsync(ReleaseChannel channel, int max, CancellationToken ct);
}
