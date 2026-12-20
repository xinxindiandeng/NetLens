namespace NetLens.Modules.Flows;

/// <summary>流缺口（64 位扩展序号区间，<see cref="Start"/> 含、<see cref="End"/> 不含）。</summary>
public readonly record struct StreamGap(long Start, long End)
{
    /// <summary>缺口字节数。</summary>
    public long Length => Math.Max(0, End - Start);
}
