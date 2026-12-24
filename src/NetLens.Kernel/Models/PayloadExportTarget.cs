namespace NetLens.Kernel.Models;

/// <summary>载荷导出的目标类型（单包传输层载荷 / 流重组载荷）。</summary>
public enum PayloadExportTarget
{
    /// <summary>单包传输层载荷（IP 负载中的 TCP/UDP 载荷）。</summary>
    Packet,

    /// <summary>流重组载荷（TCP 重组或 UDP 数据报载荷，按方向）。</summary>
    Flow,
}
