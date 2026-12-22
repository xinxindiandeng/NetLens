namespace NetLens.Kernel.Scheduling;

/// <summary>线程/任务通道（主文档 §16.4；不同通道相互隔离配额与优先级）。</summary>
public enum WorkLane
{
    /// <summary>实时通道（抓包读/存储写等不可阻塞的主链路）。</summary>
    Realtime,

    /// <summary>交互通道（用户点击触发的短任务）。</summary>
    Interactive,

    /// <summary>管线通道（解析/过滤/重组等有界并发任务）。</summary>
    Pipeline,

    /// <summary>批处理通道（导出/索引/分析批任务）。</summary>
    Batch,

    /// <summary>后台通道（可延迟的低优先级任务）。</summary>
    Background,

    /// <summary>维护通道（温卸载/清理/Trim 等）。</summary>
    Maintenance,
}
