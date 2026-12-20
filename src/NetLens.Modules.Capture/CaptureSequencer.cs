namespace NetLens.Modules.Capture;

/// <summary>会话内序号唯一分配点（主文档 §21）：其他组件不得自造序号。</summary>
public sealed class CaptureSequencer
{
    private long _next;

    /// <summary>从指定起始序号构造（默认从 1 开始）。</summary>
    public CaptureSequencer(long start = 1)
    {
        _next = start - 1;
    }

    /// <summary>当前已分配的最大序号。</summary>
    public long Last => Interlocked.Read(ref _next);

    /// <summary>分配下一个连续序号（线程安全、单调递增）。</summary>
    public long Next() => Interlocked.Increment(ref _next);
}
