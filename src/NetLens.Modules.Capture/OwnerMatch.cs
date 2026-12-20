namespace NetLens.Modules.Capture;

using NetLens.Kernel.Models;

/// <summary>
/// 归属解析命中结果（系统连接表 / ETW 兜底 / 历史缓存共用）：
/// 同时携带 PID 与来源、置信度，避免缓存命中后把 ETW 推断归属误标成连接表 High。
/// </summary>
/// <param name="Pid">持有进程 PID（0 表示未命中）。</param>
/// <param name="Source">归属来源（<see cref="AppAttributionSource.WindowsTcpTable"/> 等）。</param>
/// <param name="Confidence">归属置信度：连接表为 High，ETW 时间窗推断为 Inferred。</param>
internal readonly record struct OwnerMatch(
    int Pid,
    AppAttributionSource Source,
    AttributionConfidence Confidence)
{
    /// <summary>未命中占位值（PID 0）。</summary>
    public static OwnerMatch None => default;

    /// <summary>是否命中有效进程。</summary>
    public bool IsResolved => Pid > 0;
}
