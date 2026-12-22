namespace NetLens.Kernel.Scheduling;

/// <summary>已批准的内存额度凭证（释放即归还；不可超卖；主文档 §3.6.1）。</summary>
public sealed class MemoryLease : IDisposable
{
    private readonly Action<MemoryLease, long>? _onResize;
    private readonly Action<MemoryLease>? _onDispose;
    private long _bytes;
    private int _disposed;

    /// <summary>创建一份内存租约（通常由 <c>IMemoryGovernor</c> 实现调用）。</summary>
    /// <param name="kind">租约用途。</param>
    /// <param name="account">记账账户。</param>
    /// <param name="bytes">批准字节数（不得为负）。</param>
    /// <param name="onResize">调整额度回调（可选）。</param>
    /// <param name="onDispose">归还回调（可选）。</param>
    public MemoryLease(
        MemoryLeaseKind kind,
        string account,
        long bytes,
        Action<MemoryLease, long>? onResize = null,
        Action<MemoryLease>? onDispose = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentNullException.ThrowIfNull(account);
        Kind = kind;
        Account = account;
        _bytes = bytes;
        _onResize = onResize;
        _onDispose = onDispose;
    }

    /// <summary>当前批准字节数。</summary>
    public long Bytes => Volatile.Read(ref _bytes);

    /// <summary>租约用途。</summary>
    public MemoryLeaseKind Kind { get; }

    /// <summary>记账账户。</summary>
    public string Account { get; }

    /// <summary>是否仍有效（未释放）。</summary>
    public bool IsValid => Volatile.Read(ref _disposed) == 0;

    /// <summary>尝试调整租约额度（已释放或为负时返回 <c>false</c>）。</summary>
    /// <param name="newBytes">新的批准字节数。</param>
    public bool TryResize(long newBytes)
    {
        if (newBytes < 0 || Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        Volatile.Write(ref _bytes, newBytes);
        _onResize?.Invoke(this, newBytes);
        return true;
    }

    /// <summary>归还额度（幂等）。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _onDispose?.Invoke(this);
        GC.SuppressFinalize(this);
    }
}
