namespace NetLens.Services.Follow;

using NetLens.Kernel.Models;

/// <summary>追踪流结果：结构化统计 + 已格式化文本。</summary>
public sealed record FollowStreamResult(
    long FlowId,
    FlowKey Key,
    ProtocolId Application,
    string Text,
    int ForwardBytes,
    int ReverseBytes,
    int GapCount,
    int DatagramCount,
    int PacketCount);
