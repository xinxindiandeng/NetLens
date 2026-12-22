namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>故障上报/查询（主文档 §11.4）。</summary>
public interface IFaultReporter
{
    /// <summary>上报一条故障。</summary>
    /// <param name="fault">故障事件。</param>
    void Report(FaultEvent fault);

    /// <summary>查询最近故障。</summary>
    /// <param name="max">最多返回条数（默认 50）。</param>
    IReadOnlyList<FaultEvent> Recent(int max = 50);
}
