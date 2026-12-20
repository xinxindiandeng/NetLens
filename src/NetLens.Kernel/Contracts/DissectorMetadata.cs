namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>解析器元数据。</summary>
public sealed record DissectorMetadata(
    string DisplayName,
    string FilterName,
    ProtocolLayer Layer,
    int Priority = 100,
    IReadOnlyList<int>? DefaultPorts = null,
    string? PatternHint = null,
    bool RequiresReassembly = false);
