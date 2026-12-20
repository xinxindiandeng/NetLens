namespace NetLens.Application.Dto;

/// <summary>协议工具条目；<see cref="Implemented"/> 为 false 表示规划中（界面灰显，不假装可用）。</summary>
public sealed record ProtocolToolDto(string Id, string Family, string Name, string Hint, bool Implemented);

/// <summary>工具执行结果（已格式化文本，UI 直接展示）。</summary>
public sealed record ProtocolToolResultDto(string ToolId, string Output);

/// <summary>单包原始字节的 Hex 文本（供工具箱「带入当前包」）。</summary>
public sealed record PacketHexDto(long PacketId, long Sequence, int TotalBytes, string Hex, bool Truncated);
