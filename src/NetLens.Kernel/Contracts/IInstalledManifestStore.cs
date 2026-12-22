namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>已安装组件/文件清单（<c>installed.json</c>，局部 diff 基准；主文档 §3.8.2）。</summary>
public interface IInstalledManifestStore
{
    /// <summary>加载已安装清单。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<InstalledManifest> LoadAsync(CancellationToken ct);

    /// <summary>保存已安装清单。</summary>
    /// <param name="manifest">清单。</param>
    /// <param name="ct">取消令牌。</param>
    Task SaveAsync(InstalledManifest manifest, CancellationToken ct);

    /// <summary>尝试获取相对路径对应的已知 SHA-256。</summary>
    /// <param name="relativePath">相对路径。</param>
    /// <param name="sha256">SHA-256（十六进制小写）。</param>
    bool TryGetFileHash(string relativePath, out string sha256);
}
