namespace NetLens.Modules.Update;

using System.Security.Cryptography;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>更新下载器最小实现：下载/续传/限速尚未实现（Unsupported）；磁盘文件大小与 SHA-256 校验已实现。</summary>
public sealed class FileUpdateDownloader : IUpdateDownloader
{
    /// <inheritdoc />
    public Task<UpdateDownloadResult> DownloadAsync(
        UpdateAsset asset,
        string destinationPath,
        UpdateDownloadOptions options,
        IProgress<UpdateProgress>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        _ = destinationPath;
        _ = progress;
        throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "update.downloader_unsupported", "更新资产下载（断点续传/限速/流式哈希）尚未实现。"));
    }

    /// <inheritdoc />
    public async Task<bool> VerifyFileAsync(string path, UpdateFileEntry file, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(file.Sha256) || !File.Exists(path))
        {
            return false;
        }

        var info = new FileInfo(path);
        if (info.Length != file.Size)
        {
            return false;
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return string.Equals(Convert.ToHexStringLower(hash), file.Sha256.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
