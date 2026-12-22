namespace NetLens.Modules.Rules;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 内存原始包拦截控制器（最小实现）：维护待判决队列与已提交判决记录。
/// 真实驱动后端（WinDivert/NFQUEUE）未实现；组合根默认 <see cref="IsSupported"/> 为 <c>false</c>，测试可显式开启。
/// </summary>
public sealed class InMemoryRawInterceptController : IRawInterceptController
{
    private readonly object _gate = new();
    private readonly List<PendingIntercept> _pending = [];
    private readonly List<(Guid InterceptId, RawInterceptDecision Decision)> _decisions = [];
    private readonly bool _supported;

    /// <summary>构造拦截控制器。</summary>
    /// <param name="isSupported">是否声明具备拦截后端（默认 false）。</param>
    public InMemoryRawInterceptController(bool isSupported = false)
    {
        _supported = isSupported;
    }

    /// <inheritdoc />
    public bool IsSupported => _supported;

    /// <inheritdoc />
    public IReadOnlyList<PendingIntercept> Pending
    {
        get
        {
            lock (_gate)
            {
                return [.. _pending];
            }
        }
    }

    /// <summary>已提交的判决记录（测试断言用）。</summary>
    public IReadOnlyList<(Guid InterceptId, RawInterceptDecision Decision)> Decisions
    {
        get
        {
            lock (_gate)
            {
                return [.. _decisions];
            }
        }
    }

    /// <inheritdoc />
    public event Action? PendingChanged;

    /// <summary>加入一个等待判决的拦截项；空 ID 自动分配。</summary>
    /// <param name="intercept">拦截项。</param>
    public PendingIntercept Enqueue(PendingIntercept intercept)
    {
        ArgumentNullException.ThrowIfNull(intercept);
        var item = intercept.Id == Guid.Empty ? intercept with { Id = Guid.NewGuid() } : intercept;
        lock (_gate)
        {
            _pending.Add(item);
        }

        PendingChanged?.Invoke();
        return item;
    }

    /// <inheritdoc />
    public ValueTask SubmitDecisionAsync(Guid interceptId, RawInterceptDecision decision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ct.ThrowIfCancellationRequested();
        if (!_supported)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "raw.intercept_unsupported", "Raw packet interception backend is unavailable."));
        }

        lock (_gate)
        {
            var index = -1;
            for (var i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].Id == interceptId)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "raw.intercept_gone", "Intercept is no longer pending."));
            }

            _pending.RemoveAt(index);
            _decisions.Add((interceptId, decision));
        }

        PendingChanged?.Invoke();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask AbortAllAsync(string reason, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _pending.Clear();
        }

        PendingChanged?.Invoke();
        return ValueTask.CompletedTask;
    }
}
