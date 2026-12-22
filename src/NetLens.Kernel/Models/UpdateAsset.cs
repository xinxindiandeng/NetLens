namespace NetLens.Kernel.Models;

/// <summary>发布资产（主文档 §3.8.1）。</summary>
/// <param name="Name">文件名。</param>
/// <param name="DownloadUrl">下载地址。</param>
/// <param name="Size">字节数。</param>
/// <param name="Sha256">SHA-256（可空）。</param>
/// <param name="Kind">资产种类。</param>
/// <param name="RuntimeIdentifier">运行时标识（可空）。</param>
/// <param name="ComponentId">组件 ID（可空）。</param>
public sealed record UpdateAsset(
    string Name,
    string DownloadUrl,
    long Size,
    string? Sha256,
    UpdateAssetKind Kind,
    string? RuntimeIdentifier = null,
    string? ComponentId = null);
