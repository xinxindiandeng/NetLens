namespace NetLens.Modules.Ai;

using NetLens.Kernel.Contracts;

/// <summary>
/// AI Provider 断路器（M13）：同一 Provider 连续失败达到阈值后打开（默认 3 次 / 30 秒），
/// 打开期间路由器直接降级离线并记 <c>AI-2001</c>；冷却结束后自动半开，下一次成功即清零计数。
/// </summary>
public sealed class AiCircuitBreaker
{
    private readonly object _sync = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _failureThreshold;
    private readonly TimeSpan _openDuration;
    private readonly IClock _clock;

    /// <summary>构造断路器。</summary>
    /// <param name="failureThreshold">连续失败阈值（缺省 3，最小 1）。</param>
    /// <param name="openDuration">打开持续时间（缺省 30 秒）。</param>
    /// <param name="clock">时钟（缺省 <see cref="SystemClock.Instance"/>）。</param>
    public AiCircuitBreaker(int failureThreshold = 3, TimeSpan? openDuration = null, IClock? clock = null)
    {
        _failureThreshold = Math.Max(1, failureThreshold);
        _openDuration = openDuration ?? TimeSpan.FromSeconds(30);
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>连续失败阈值。</summary>
    public int FailureThreshold => _failureThreshold;

    /// <summary>打开持续时间。</summary>
    public TimeSpan OpenDuration => _openDuration;

    /// <summary>指定 Provider 是否处于打开状态（冷却结束后自动变为关闭）。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public bool IsOpen(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        lock (_sync)
        {
            return _entries.TryGetValue(providerId.Trim(), out var entry) && _clock.UtcNow < entry.OpenUntil;
        }
    }

    /// <summary>剩余打开时长（未打开返回 <c>null</c>）。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public TimeSpan? RemainingOpen(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return null;
        }

        lock (_sync)
        {
            if (!_entries.TryGetValue(providerId.Trim(), out var entry))
            {
                return null;
            }

            var remaining = entry.OpenUntil - _clock.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : null;
        }
    }

    /// <summary>当前连续失败次数（打开期间为 0，冷却后从 0 重新计数）。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public int FailureCount(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return 0;
        }

        lock (_sync)
        {
            return _entries.TryGetValue(providerId.Trim(), out var entry) ? entry.Failures : 0;
        }
    }

    /// <summary>记录一次成功：清零连续失败并关闭断路器。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public void RecordSuccess(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        lock (_sync)
        {
            _entries[providerId.Trim()] = new Entry(0, default);
        }
    }

    /// <summary>记录一次失败：达到阈值时打开断路器并重置连续计数。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public void RecordFailure(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        lock (_sync)
        {
            var key = providerId.Trim();
            var failures = _entries.TryGetValue(key, out var entry) ? entry.Failures : 0;
            failures++;
            if (failures >= _failureThreshold)
            {
                _entries[key] = new Entry(0, _clock.UtcNow + _openDuration);
                return;
            }

            _entries[key] = new Entry(failures, default);
        }
    }

    /// <summary>清除指定 Provider 的断路器状态（测试或用户手动重置）。</summary>
    /// <param name="providerId">Provider 标识（可空 = 清空全部）。</param>
    public void Reset(string? providerId = null)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(providerId))
            {
                _entries.Clear();
                return;
            }

            _entries.Remove(providerId.Trim());
        }
    }

    private readonly record struct Entry(int Failures, DateTimeOffset OpenUntil);
}
