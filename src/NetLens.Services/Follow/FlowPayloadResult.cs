namespace NetLens.Services.Follow;

using NetLens.Kernel.Models;

/// <summary>流载荷（单方向重组字节与统计），供载荷导出使用。</summary>
/// <param name="FlowId">流 ID。</param>
/// <param name="Key">流五元组键。</param>
/// <param name="Application">应用层协议。</param>
/// <param name="Direction">方向（正向 A→B / 反向 B→A）。</param>
/// <param name="Bytes">该方向重组后的载荷字节（UDP 为各数据报载荷顺序拼接）。</param>
/// <param name="GapCount">该方向缺口数（TCP 乱序/丢包造成的未补齐段）。</param>
/// <param name="PacketCount">流内包数。</param>
public sealed record FlowPayloadResult(
    long FlowId,
    FlowKey Key,
    ProtocolId Application,
    FlowDirection Direction,
    ReadOnlyMemory<byte> Bytes,
    int GapCount,
    int PacketCount);
