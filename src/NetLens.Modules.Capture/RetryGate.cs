namespace NetLens.Modules.Capture;

/// <summary>限频重试门：同一键在间隔内只放行一次（用于未命中后的强制刷新，避免每包重复系统调用）。</summary>
internal sealed class RetryGate<TKey>
    where TKey : notnull
{
    private const int MaxEntries = 1024;
    private readonly Dictionary<TKey, long> _lastAttemptAt = [];
    private readonly long _intervalMs;

    /// <summary>构造重试门。</summary>
    /// <param name="intervalMs">同一键两次放行的最小间隔（毫秒）。</param>
    public RetryGate(long intervalMs) => _intervalMs = intervalMs;

    /// <summary>尝试放行一次重试；间隔内重复调用返回 <c>false</c>。</summary>
    public bool TryEnter(TKey key)
    {
        var now = Environment.TickCount64;
        if (_lastAttemptAt.TryGetValue(key, out var last) && now - last < _intervalMs)
        {
            return false;
        }

        if (_lastAttemptAt.Count >= MaxEntries)
        {
            _lastAttemptAt.Clear();
        }

        _lastAttemptAt[key] = now;
        return true;
    }
}
