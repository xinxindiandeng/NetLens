namespace NetLens.Modules.Update;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>版本源占位实现：GitHub Releases/镜像 HTTP/ETag/限流尚未接入，所有查询返回结构化 <see cref="ErrorKind.Unsupported"/>。</summary>
public sealed class UnsupportedReleaseFeed : IReleaseFeed
{
    private const string Reason = "GitHub/镜像版本源未接入：HTTP 请求、ETag 缓存、限流退避与资产解析尚未实现；可改用离线更新包导入。";

    /// <inheritdoc />
    public string Id => "unavailable";

    /// <inheritdoc />
    public Task<UpdateCheckResult> GetLatestAsync(UpdateCheckRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "update.feed_unsupported", Reason));
    }

    /// <inheritdoc />
    public Task<ReleaseInfo?> GetReleaseAsync(SemanticVersion version, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "update.feed_unsupported", Reason));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ReleaseInfo> ListReleasesAsync(ReleaseChannel channel, int max, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        if (max <= 0 || channel is < ReleaseChannel.Stable or > ReleaseChannel.Nightly)
        {
            yield break;
        }

        ct.ThrowIfCancellationRequested();
        throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "update.feed_unsupported", Reason));
    }
}
