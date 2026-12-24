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
