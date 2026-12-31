namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>协议工具条目；<see cref="Implemented"/> 为 false 表示规划中（界面灰显，不假装可用）。</summary>
public sealed record ProtocolToolDto(string Id, string Family, string Name, string Hint, bool Implemented);

/// <summary>工具执行结果（已格式化文本，UI 直接展示）。</summary>
public sealed record ProtocolToolResultDto(string ToolId, string Output);

/// <summary>
/// 单包字节视图（供工具箱「带入当前包」与详情坞字节查看器）。
/// <see cref="Unavailable"/> 为 true 时不带字节，只在 <see cref="SourceNote"/> 说明原因（§24.2 B4）；
/// 可用时 <see cref="SourceNote"/> 显示来源说明（如载荷起点、流内偏移）。
/// </summary>
public sealed record PacketHexDto(
    long PacketId,
    long Sequence,
    int TotalBytes,
    string Hex,
    bool Truncated,
    ByteViewSource Source = ByteViewSource.RawFrame,
    bool Unavailable = false,
    string? SourceNote = null,
    IReadOnlyList<ByteRegion>? Regions = null,
    int Offset = 0,
    int? FocusOffset = null);
