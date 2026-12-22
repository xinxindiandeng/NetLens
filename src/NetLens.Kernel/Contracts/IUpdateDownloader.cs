namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>下载与流式哈希（主文档 §3.8.2）。</summary>
public interface IUpdateDownloader
{
    /// <summary>下载资产到目标路径（支持续传/限速/进度，同时计算 SHA-256）。</summary>
    /// <param name="asset">发布资产。</param>
    /// <param name="destinationPath">目标文件路径。</param>
    /// <param name="options">下载选项。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateDownloadResult> DownloadAsync(
        UpdateAsset asset,
        string destinationPath,
        UpdateDownloadOptions options,
        IProgress<UpdateProgress>? progress,
        CancellationToken ct);

    /// <summary>校验磁盘文件与文件条目哈希/大小是否一致。</summary>
    /// <param name="path">文件路径。</param>
    /// <param name="file">文件条目。</param>
    /// <param name="ct">取消令牌。</param>
    Task<bool> VerifyFileAsync(string path, UpdateFileEntry file, CancellationToken ct);
}
