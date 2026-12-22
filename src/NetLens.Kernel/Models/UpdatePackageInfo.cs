namespace NetLens.Kernel.Models;

/// <summary>离线/已下载包摘要（主文档 §3.8.1）。</summary>
/// <param name="FilePath">包文件路径。</param>
/// <param name="Manifest">更新清单。</param>
/// <param name="IsSigned">是否有签名。</param>
/// <param name="IsTrusted">是否通过信任校验。</param>
/// <param name="SizeBytes">包字节数。</param>
/// <param name="Warnings">告警。</param>
public sealed record UpdatePackageInfo(
    string FilePath,
    UpdateManifest Manifest,
    bool IsSigned,
    bool IsTrusted,
    long SizeBytes,
    IReadOnlyList<string> Warnings);
