namespace NetLens.Kernel.Models;

/// <summary>已安装受管文件条目（主文档 §19 辅助记录）。</summary>
/// <param name="Path">相对路径。</param>
/// <param name="Size">文件字节数。</param>
/// <param name="Sha256">文件 SHA-256（十六进制小写）。</param>
public sealed record InstalledFile(
    string Path,
    long Size,
    string Sha256);
