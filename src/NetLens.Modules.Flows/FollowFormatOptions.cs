namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>追踪流输出选项。</summary>
public sealed record FollowFormatOptions(
    FlowDirection? Only = null,
    bool IncludeHex = false,
    int MaxBytes = 1024 * 1024);
