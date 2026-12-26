namespace NetLens.Services.Plugins;

using NetLens.Kernel.Contracts;
using NetLens.Modules.Plugins;

/// <summary>
/// 插件服务门面（M15 / §5）：包装 <see cref="PluginManager"/> 的发现 / 列表 / 加载 / 卸载 / 重载 /
/// 启停 / 权限授予与扩展点查询；不缓存额外状态，权限位与失败计数以管理器为准。
/// </summary>
public sealed class PluginService
{
    private readonly PluginManager _manager;

    /// <summary>构造服务门面。</summary>
    /// <param name="manager">插件管理器（模块实现）。</param>
    public PluginService(PluginManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        _manager = manager;
    }

    /// <summary>插件根目录。</summary>
    public string PluginsDirectory => _manager.PluginsDirectory;

    /// <summary>发现插件（扫描清单与校验，不执行插件代码）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<PluginInfo>> DiscoverAsync(CancellationToken ct = default) => _manager.DiscoverAsync(ct);

    /// <summary>当前插件快照。</summary>
    public IReadOnlyList<PluginInfo> List() => _manager.List();

    /// <summary>已授予某插件的权限位。</summary>
    /// <param name="pluginId">插件标识。</param>
    public PluginPermissions GrantedPermissions(string pluginId) => _manager.GrantedPermissions(pluginId);

    /// <summary>全部插件扩展点。</summary>
    public IReadOnlyList<PluginExtension> Extensions() => _manager.Extensions();

    /// <summary>加载插件。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<PluginInfo> LoadAsync(string pluginId, CancellationToken ct = default) => _manager.LoadAsync(pluginId, ct);

    /// <summary>卸载插件（LIFO 回滚扩展点）。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<PluginInfo> UnloadAsync(string pluginId, CancellationToken ct = default) => _manager.UnloadAsync(pluginId, ct);

    /// <summary>重载插件。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<PluginInfo> ReloadAsync(string pluginId, CancellationToken ct = default) => _manager.ReloadAsync(pluginId, ct);

    /// <summary>启用 / 禁用插件。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="enabled">是否启用。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<PluginInfo> SetEnabledAsync(string pluginId, bool enabled, CancellationToken ct = default) => _manager.SetEnabledAsync(pluginId, enabled, ct);

    /// <summary>授予 / 撤销插件权限（撤销后立即卸载已加载插件）。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="permissions">权限位。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<PluginInfo> GrantPermissionsAsync(string pluginId, PluginPermissions permissions, CancellationToken ct = default) =>
        _manager.GrantPermissionsAsync(pluginId, permissions, ct);
}
