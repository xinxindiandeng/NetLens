namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>更新包/离线包读取（主文档 §3.8.2）。</summary>
public interface IUpdatePackageReader
{
    /// <summary>打开更新包并返回摘要。</summary>
    /// <param name="packagePath">包文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UpdatePackageInfo> OpenAsync(string packagePath, CancellationToken ct);

    /// <summary>枚举包内文件条目。</summary>
    /// <param name="packagePath">包文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    IAsyncEnumerable<UpdateFileEntry> EnumerateFilesAsync(string packagePath, CancellationToken ct);
}
