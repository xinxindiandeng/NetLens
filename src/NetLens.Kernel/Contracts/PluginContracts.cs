namespace NetLens.Kernel.Contracts;

/// <summary>插件形态（§14.2）：声明式无代码；进程内可卸载；进程外隔离。</summary>
public enum PluginKind
{
    /// <summary>纯数据声明（knowledge / analysis-rules / filter-fields / format-spec / ui-panels）。</summary>
    Declarative = 0,

    /// <summary>进程内 <c>AssemblyLoadContext</c> 加载（当前未实现装载器）。</summary>
    DotNet = 1,

    /// <summary>独立宿主进程（当前未实现装载器）。</summary>
    ProcessIsolated = 2,
}

/// <summary>插件生命周期状态（§14.2）。</summary>
public enum PluginState
{
    /// <summary>已发现（清单有效，但尚未注册任何扩展点）。</summary>
    Discovered = 0,

    /// <summary>等待用户授权权限位。</summary>
    PendingPermission = 1,

    /// <summary>已加载并注册成功。</summary>
    Loaded = 2,

    /// <summary>已禁用（用户禁用或失败熔断）。</summary>
    Disabled = 3,

    /// <summary>加载失败。</summary>
    Failed = 4,

    /// <summary>与宿主不兼容（版本或宿主能力不足）。</summary>
    Incompatible = 5,
}

/// <summary>插件清单（<c>plugins/&lt;id&gt;/plugin.json</c> 解析结果；当前只落地最小字段面）。</summary>
public sealed record IPluginManifest(
    string Id,
    string Name,
    string Version,
    string MinHostVersion,
    PluginKind Kind,
    string? EntryAssembly,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<string> RequiredModules,
    string? Author = null,
    string? Description = null);

/// <summary>插件状态摘要（设置页 / 诊断用；不含内容与授权数据）。</summary>
public sealed record PluginInfo(
    string Id,
    string Name,
    string Version,
    PluginKind Kind,
    PluginState State,
    IReadOnlyList<string> Capabilities,
    int FailureCount = 0,
    string? LastError = null);

/// <summary>插件宿主契约：发现清单并列出状态。</summary>
public interface IPluginHost
{
    /// <summary>扫描插件目录并校验清单；不执行插件代码。</summary>
    Task<IReadOnlyList<PluginInfo>> DiscoverAsync(CancellationToken ct = default);

    /// <summary>当前已知插件（按 <see cref="PluginInfo.Id"/> 升序）。</summary>
    IReadOnlyList<PluginInfo> List();
}
