namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>清单签名与文件哈希校验（主文档 §3.8.2）。</summary>
public interface IUpdateManifestVerifier
{
    /// <summary>校验清单签名。</summary>
    /// <param name="manifest">更新清单。</param>
    /// <param name="signature">签名字节。</param>
    /// <param name="ct">取消令牌。</param>
    Task<ManifestVerificationResult> VerifyManifestAsync(UpdateManifest manifest, ReadOnlyMemory<byte> signature, CancellationToken ct);

    /// <summary>校验目录下全部受管文件。</summary>
    /// <param name="rootDir">根目录。</param>
    /// <param name="files">文件条目。</param>
    /// <param name="ct">取消令牌。</param>
    Task<ManifestVerificationResult> VerifyFilesAsync(string rootDir, IReadOnlyList<UpdateFileEntry> files, CancellationToken ct);
}
