namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>追踪流结果 DTO（含已格式化文本与统计）。</summary>
public sealed record FollowStreamDto(
    long FlowId,
    string FlowKey,
    ProtocolId Application,
    string Text,
    int ForwardBytes,
    int ReverseBytes,
    int GapCount,
    int DatagramCount,
    int PacketCount);
