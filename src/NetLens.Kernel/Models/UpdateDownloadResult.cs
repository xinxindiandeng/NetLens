namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>下载结果（主文档 §19 辅助记录）。</summary>
/// <param name="Path">下载落盘路径。</param>
/// <param name="Bytes">下载字节数。</param>
/// <param name="Resumed">是否续传。</param>
/// <param name="Sha256">文件 SHA-256（十六进制小写）。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
public sealed record UpdateDownloadResult(
    string Path,
    long Bytes,
    bool Resumed,
    string Sha256,
    ErrorInfo? Error);
