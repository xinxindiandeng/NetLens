namespace NetLens.Services.Follow;

using NetLens.Kernel.Models;

/// <summary>追踪流选项。</summary>
/// <param name="Only">仅输出指定方向；<c>null</c> 表示双向都输出。</param>
/// <param name="IncludeHex">是否以 Hex 转储代替文本。</param>
/// <param name="MaxBytes">每个方向最多采集/显示的字节数。</param>
public sealed record FollowOptions(
    FlowDirection? Only = null,
    bool IncludeHex = false,
    int MaxBytes = 1024 * 1024);
