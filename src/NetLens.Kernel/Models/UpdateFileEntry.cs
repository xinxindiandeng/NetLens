namespace NetLens.Kernel.Models;

/// <summary>文件条目（相对路径 + 哈希 + 动作；主文档 §3.8.1）。</summary>
/// <param name="Path">相对路径。</param>
/// <param name="Size">字节数。</param>
/// <param name="Sha256">SHA-256（十六进制小写）。</param>
/// <param name="ComponentId">所属组件（可空）。</param>
/// <param name="Action">文件动作。</param>
/// <param name="DeltaFromSha256">增量基线哈希（可空）。</param>
/// <param name="DeltaSizeBytes">增量包字节数（可空）。</param>
public sealed record UpdateFileEntry(
    string Path,
    long Size,
    string Sha256,
    string? ComponentId,
    UpdateFileAction Action,
    string? DeltaFromSha256 = null,
    long? DeltaSizeBytes = null);
