namespace NetLens.Kernel.Models;

/// <summary>包处理结论。</summary>
public enum PacketVerdict
{
    None,
    Pass,
    Modified,
    Blocked,
    Dropped,
}
