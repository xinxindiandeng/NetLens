namespace NetLens.Modules.Update;

using System.Security.Cryptography;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>清单/文件校验最小实现：清单 ECDSA 验签未实现（Unsupported）；目录文件大小与 SHA-256 校验已实现并防路径穿越。</summary>
public sealed class FileUpdateManifestVerifier : IUpdateManifestVerifier
{
    /// <inheritdoc />
    public Task<ManifestVerificationResult> VerifyManifestAsync(UpdateManifest manifest, ReadOnlyMemory<byte> signature, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ct.ThrowIfCancellationRequested();
        _ = signature;
        return Task.FromResult(new ManifestVerificationResult(
            false,
            manifest.SignatureKeyId,
            new ErrorInfo(ErrorKind.Unsupported, "update.verifier_unsupported", "清单签名校验（ECDSA P-256）尚未实现。"),
            []));
    }

    /// <inheritdoc />
    public async Task<ManifestVerificationResult> VerifyFilesAsync(string rootDir, IReadOnlyList<UpdateFileEntry> files, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDir);
        ArgumentNullException.ThrowIfNull(files);
        var root = Path.GetFullPath(rootDir);
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var failed = new List<string>();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!await VerifyFileAsync(root, rootWithSeparator, file, ct).ConfigureAwait(false))
            {
                failed.Add(file.Path);
            }
        }

        return new ManifestVerificationResult(
            failed.Count == 0,
            null,
            failed.Count == 0 ? null : new ErrorInfo(ErrorKind.Validation, "update.file_verification_failed", $"{failed.Count} 个文件校验失败。"),
            failed);
    }

    private static async Task<bool> VerifyFileAsync(string root, string rootWithSeparator, UpdateFileEntry file, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(file.Path) || string.IsNullOrWhiteSpace(file.Sha256))
        {
            return false;
        }

        var combined = Path.GetFullPath(Path.Combine(root, file.Path));
        if (!combined.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!File.Exists(combined))
        {
            return false;
        }

        var info = new FileInfo(combined);
        if (info.Length != file.Size)
        {
            return false;
        }

        await using var stream = new FileStream(combined, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return string.Equals(Convert.ToHexStringLower(hash), file.Sha256.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
