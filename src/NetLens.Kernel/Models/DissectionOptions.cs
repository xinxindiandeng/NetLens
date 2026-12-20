namespace NetLens.Kernel.Models;

/// <summary>解析选项（默认值即规范值）。</summary>
public sealed record DissectionOptions(
    bool EnableTcpReassembly = true,
    bool EnableHeuristicDissectors = true,
    bool EnableTSharkFallback = false,
    int MaxDepth = 16,
    int MaxNodesPerPacket = 512);
