namespace NetLens.Modules.Update;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>更新包读取占位实现：zip/清单安全解析（zip-slip/zip bomb 防护）尚未实现，返回结构化 <see cref="ErrorKind.Unsupported"/>。</summary>
public sealed class FileUpdatePackageReader : IUpdatePackageReader
{
    private const string Reason = "更新包读取（zip 安全解压、清单解析）尚未实现。";

    /// <inheritdoc />
    public Task<UpdatePackageInfo> OpenAsync(string packagePath, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _ = packagePath;
        throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "update.package_reader_unsupported", Reason));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<UpdateFileEntry> EnumerateFilesAsync(string packagePath, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        if (string.IsNullOrWhiteSpace(packagePath))
        {
            yield break;
        }

        ct.ThrowIfCancellationRequested();
        throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "update.package_reader_unsupported", Reason));
    }
}
