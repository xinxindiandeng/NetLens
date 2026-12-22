namespace NetLens.Kernel.Contracts;

/// <summary>OS 凭据库（GitHub Token 等；实现位于 Platform 的 <c>OsSecretStore</c>；主文档 §3.8.2）。</summary>
public interface ISecretStore
{
    /// <summary>读取凭据（不存在返回 <c>null</c>）。</summary>
    /// <param name="key">凭据键。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string?> GetAsync(string key, CancellationToken ct);

    /// <summary>写入凭据。</summary>
    /// <param name="key">凭据键。</param>
    /// <param name="value">凭据值。</param>
    /// <param name="ct">取消令牌。</param>
    Task SetAsync(string key, string value, CancellationToken ct);

    /// <summary>删除凭据。</summary>
    /// <param name="key">凭据键。</param>
    /// <param name="ct">取消令牌。</param>
    Task DeleteAsync(string key, CancellationToken ct);
}
