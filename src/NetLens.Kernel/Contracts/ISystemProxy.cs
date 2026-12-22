namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>系统代理契约：读取/启用/恢复操作系统级代理设置（实现位于平台或代理模块）。</summary>
public interface ISystemProxy
{
    /// <summary>读取当前系统代理状态。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<SystemProxyState> GetStateAsync(CancellationToken ct);

    /// <summary>启用系统代理并返回修改前快照（供恢复）。</summary>
    /// <param name="settings">代理设置。</param>
    /// <param name="ct">取消令牌。</param>
    Task<SystemProxySnapshot> EnableAsync(SystemProxySettings settings, CancellationToken ct);

    /// <summary>按快照恢复系统代理设置。</summary>
    /// <param name="snapshot">启用时记录的快照。</param>
    /// <param name="ct">取消令牌。</param>
    Task RestoreAsync(SystemProxySnapshot snapshot, CancellationToken ct);
}
