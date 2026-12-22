namespace NetLens.Kernel.Scheduling;

/// <summary>通道执行载体（主文档 §16.4）。</summary>
public enum ThreadingKind
{
    /// <summary>专用线程（抓包读/单循环等对时延敏感的场景）。</summary>
    DedicatedThread,

    /// <summary>线程池上的有界并发计数。</summary>
    LimiterOnPool,

    /// <summary>单消费者串行循环。</summary>
    SingleLoop,
}
