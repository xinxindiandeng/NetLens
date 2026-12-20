namespace NetLens.Modules.Capture;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 应用范围过滤装饰器：包装任意抓包源，只向下游交付目标应用的包，并附带进程归属（<see cref="RawPacket.Ownership"/>）。
/// 保持原源的交付顺序（不重排、不缓存重发），过滤只做“保留/丢弃”，不影响引用同一序列器分配的会话序号。
/// </summary>
public sealed class AppScopeCaptureSource : ICaptureSource
{
    private readonly ICaptureSource _inner;
    private readonly AppScopeFilter _filter;

    /// <summary>用应用范围过滤器包装内层抓包源。</summary>
    public AppScopeCaptureSource(ICaptureSource inner, AppScopeFilter filter)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(filter);
        _inner = inner;
        _filter = filter;
    }

    /// <summary>当前应用范围过滤器（统计/诊断用）。</summary>
    public AppScopeFilter Filter => _filter;

    /// <inheritdoc />
    public CaptureSourceKind Kind => _inner.Kind;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities => _inner.Capabilities with
    {
        SupportsAppScope = true,
        SupportsProcessAttribution = true,
    };

    /// <inheritdoc />
    public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => _inner.OpenAsync(options, ct);

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var raw in _inner.ReadAsync(ct).WithCancellation(ct).ConfigureAwait(false))
        {
            var decision = _filter.Evaluate(raw, out var ownership);
            if (decision != AppFilterDecision.Keep || ownership is null)
            {
                continue;
            }

            yield return raw with
            {
                OwnerPidHint = ownership.Pid,
                OwnerSourceHint = ownership.Source,
                OwnerConfidenceHint = ownership.Confidence,
                Ownership = ownership,
            };
        }
    }

    /// <inheritdoc />
    public ValueTask PauseAsync(CancellationToken ct) => _inner.PauseAsync(ct);

    /// <inheritdoc />
    public ValueTask ResumeAsync(CancellationToken ct) => _inner.ResumeAsync(ct);

    /// <inheritdoc />
    public ValueTask SetKernelFilterAsync(string? bpf, CancellationToken ct) => _inner.SetKernelFilterAsync(bpf, ct);

    /// <inheritdoc />
    public ValueTask CloseAsync(CancellationToken ct) => _inner.CloseAsync(ct);

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics() => _inner.GetStatistics();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _inner.DisposeAsync();
}
