namespace NetLens.Application.Dto;

/// <summary>小程序包条目（导入/列表用；<see cref="Format"/> 为画像可读名，<see cref="Status"/> 见 MiniProgramPackageStatus）。</summary>
public sealed record MiniProgramPackageDto(
    string Id,
    string DisplayName,
    string SourcePath,
    string Format,
    string Status,
    long SizeBytes,
    int? FileCount,
    string? AppId,
    string? ErrorCode,
    DateTimeOffset ModifiedAt);

/// <summary>解包结果（<see cref="ManifestPath"/> 为产物清单，含每文件 SHA-256）。</summary>
public sealed record UnpackPackageResultDto(
    string PackageId,
    string OutputDir,
    int FileCount,
    long TotalBytes,
    bool Decrypted,
    IReadOnlyList<string> Warnings,
    string ManifestPath);

/// <summary>合规授权状态（未授权前不读取任何包数据）。</summary>
/// <param name="Accepted">是否已确认授权。</param>
public sealed record WeChatConsentDto(bool Accepted);

/// <summary>包内产物文件条目（来自产物清单）。</summary>
/// <param name="Path">相对路径（<c>/</c> 分隔）。</param>
/// <param name="Size">字节数。</param>
/// <param name="Sha256">SHA-256（小写十六进制）。</param>
/// <param name="Kind">文件类型（<see cref="NetLens.Kernel.WeChat.MiniProgramFileKind"/> 名称）。</param>
public sealed record MiniProgramFileDto(string Path, long Size, string Sha256, string Kind);

/// <summary>包内文件内容（文本按严格 UTF-8 解码，非法 UTF-8 视为二进制）。</summary>
/// <param name="Path">相对路径。</param>
/// <param name="Kind">文件类型名称。</param>
/// <param name="IsText">是否可按文本呈现。</param>
/// <param name="Text">文本内容（二进制时为空串）。</param>
/// <param name="Truncated">是否因上限被截断。</param>
/// <param name="SizeBytes">文件完整字节数。</param>
/// <param name="Sha256">清单中的 SHA-256。</param>
public sealed record MiniProgramFileContentDto(
    string Path,
    string Kind,
    bool IsText,
    string Text,
    bool Truncated,
    long SizeBytes,
    string Sha256);
