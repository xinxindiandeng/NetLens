namespace NetLens.Kernel.Contracts;

/// <summary>插件形态（§14.2）：声明式无代码；进程内可卸载；进程外隔离。</summary>
public enum PluginKind
{
    /// <summary>纯数据声明（knowledge / analysis-rules / filter-fields / format-spec / ui-panels）。</summary>
    Declarative = 0,

    /// <summary>进程内 <c>AssemblyLoadContext</c> 加载（可卸载隔离）。</summary>
    DotNet = 1,

    /// <summary>独立宿主进程（进程外宿主仍为后续）。</summary>
    ProcessIsolated = 2,
}

/// <summary>插件生命周期状态（§14.2）。</summary>
public enum PluginState
{
    /// <summary>已发现（清单有效且权限已满足，尚未加载）。</summary>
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

    /// <summary>已卸载（注册已 LIFO 回滚，可重新加载）。</summary>
    Unloaded = 6,
}

/// <summary>插件权限位（§14.2；默认全关，按需授予，授权结果只存权限位）。</summary>
public sealed record PluginPermissions(
    bool ReadPackets = false,
    bool ReadDecryptedPayload = false,
    bool WritePacketFormats = false,
    bool WriteNotes = false,
    bool ProposeModification = false,
    bool RegisterAnalyzer = false,
    bool RegisterFilterField = false,
    bool RegisterKnowledge = false,
    bool RegisterUiPanel = false,
    bool NetworkAccess = false,
    bool FileSandbox = false)
{
    /// <summary>零权限（Declarative 插件默认）。</summary>
    public static PluginPermissions None { get; } = new();

    /// <summary>全部权限。</summary>
    public static PluginPermissions All { get; } = new(
        true, true, true, true, true, true, true, true, true, true, true);

    /// <summary>是否未声明任何权限。</summary>
    public bool IsEmpty => !ReadPackets && !ReadDecryptedPayload && !WritePacketFormats && !WriteNotes
        && !ProposeModification && !RegisterAnalyzer && !RegisterFilterField && !RegisterKnowledge
        && !RegisterUiPanel && !NetworkAccess && !FileSandbox;

    /// <summary>是否覆盖 <paramref name="required"/> 的全部权限位。</summary>
    public bool Covers(PluginPermissions required) =>
        (!required.ReadPackets || ReadPackets)
        && (!required.ReadDecryptedPayload || ReadDecryptedPayload)
        && (!required.WritePacketFormats || WritePacketFormats)
        && (!required.WriteNotes || WriteNotes)
        && (!required.ProposeModification || ProposeModification)
        && (!required.RegisterAnalyzer || RegisterAnalyzer)
        && (!required.RegisterFilterField || RegisterFilterField)
        && (!required.RegisterKnowledge || RegisterKnowledge)
        && (!required.RegisterUiPanel || RegisterUiPanel)
        && (!required.NetworkAccess || NetworkAccess)
        && (!required.FileSandbox || FileSandbox);

    /// <summary>已授予的权限名（camelCase，稳定顺序；用于审计与 <c>plugin-grants.json</c>）。</summary>
    public IReadOnlyList<string> GrantedNames()
    {
        var names = new List<string>();
        if (ReadPackets) names.Add("readPackets");
        if (ReadDecryptedPayload) names.Add("readDecryptedPayload");
        if (WritePacketFormats) names.Add("writePacketFormats");
        if (WriteNotes) names.Add("writeNotes");
        if (ProposeModification) names.Add("proposeModification");
        if (RegisterAnalyzer) names.Add("registerAnalyzer");
        if (RegisterFilterField) names.Add("registerFilterField");
        if (RegisterKnowledge) names.Add("registerKnowledge");
        if (RegisterUiPanel) names.Add("registerUiPanel");
        if (NetworkAccess) names.Add("networkAccess");
        if (FileSandbox) names.Add("fileSandbox");
        return names;
    }

    /// <summary>由权限名列表构造权限集；遇到未知权限名返回 <c>null</c> 并给出中文错误。</summary>
    public static PluginPermissions? FromNames(IEnumerable<string>? names, out string? error)
    {
        error = null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (names is not null)
        {
            foreach (var name in names)
            {
                if (string.IsNullOrWhiteSpace(name) || !KnownNames.Contains(name))
                {
                    error = $"PLG-2001 未知权限名：{name}";
                    return null;
                }

                set.Add(name);
            }
        }

        return new PluginPermissions(
            set.Contains("readPackets"),
            set.Contains("readDecryptedPayload"),
            set.Contains("writePacketFormats"),
            set.Contains("writeNotes"),
            set.Contains("proposeModification"),
            set.Contains("registerAnalyzer"),
            set.Contains("registerFilterField"),
            set.Contains("registerKnowledge"),
            set.Contains("registerUiPanel"),
            set.Contains("networkAccess"),
            set.Contains("fileSandbox"));
    }

    /// <summary>已知权限名集合。</summary>
    public static IReadOnlySet<string> KnownNames { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "readPackets", "readDecryptedPayload", "writePacketFormats", "writeNotes", "proposeModification",
        "registerAnalyzer", "registerFilterField", "registerKnowledge", "registerUiPanel", "networkAccess", "fileSandbox",
    };
}

/// <summary>插件配额（§14.2 清单 <c>quota</c>；超限由宿主门禁拒绝并记 <c>PLG-2001</c>）。</summary>
public sealed record PluginQuota(
    long MaxMemoryBytes = 64L * 1024 * 1024,
    int MaxCpuMsPerPacket = 5,
    int MaxPacketsPerSecond = 500,
    long MaxKvBytes = 8L * 1024 * 1024,
    int MaxKvEntries = 20000,
    int MaxNoteBytes = 65536,
    int MaxAsyncConcurrency = 2)
{
    /// <summary>默认配额。</summary>
    public static PluginQuota Default { get; } = new();
}

/// <summary>插件清单（<c>plugins/&lt;id&gt;/plugin.json</c> 解析结果）。</summary>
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
    string? Description = null,
    PluginPermissions? Permissions = null,
    PluginQuota? Quota = null);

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

/// <summary>插件注册的声明式扩展点条目（卸载时按 LIFO 回滚）。</summary>
public sealed record PluginExtension(string PluginId, string ExtensionPoint, string Key);

/// <summary>插件注册表（宿主提供；插件在 <see cref="IPluginEntry.Register"/> 中登记扩展点）。</summary>
public interface IPluginRegistration
{
    /// <summary>登记一个扩展点；<paramref name="onRollback"/> 在卸载 / 回滚时按 LIFO 调用。</summary>
    void Add(string extensionPoint, string key, Action? onRollback = null);

    /// <summary>已登记扩展点快照（按登记顺序）。</summary>
    IReadOnlyList<PluginExtension> Extensions { get; }
}

/// <summary>进程内插件入口（DotNet 形态）：程序集内实现该接口的公开类型会被实例化并调用 <see cref="Register"/>。</summary>
public interface IPluginEntry
{
    /// <summary>向宿主登记扩展点；抛异常则整插件加载失败并回滚已登记项。</summary>
    void Register(IPluginRegistration registration);
}

/// <summary>插件宿主契约：发现清单、加载 / 卸载、权限授予与失败计数。</summary>
public interface IPluginHost
{
    /// <summary>扫描插件目录并校验清单；不执行插件代码。</summary>
    Task<IReadOnlyList<PluginInfo>> DiscoverAsync(CancellationToken ct = default);

    /// <summary>当前已知插件（按 <see cref="PluginInfo.Id"/> 升序）。</summary>
    IReadOnlyList<PluginInfo> List();

    /// <summary>加载插件（单飞：同一插件的并发加载合并为一次）；失败返回 <see cref="PluginState.Failed"/> 摘要。</summary>
    Task<PluginInfo> LoadAsync(string pluginId, CancellationToken ct = default);

    /// <summary>卸载插件（LIFO 回滚注册并释放可卸载加载上下文）。</summary>
    Task<PluginInfo> UnloadAsync(string pluginId, CancellationToken ct = default);

    /// <summary>重新加载（卸载后再次加载）。</summary>
    Task<PluginInfo> ReloadAsync(string pluginId, CancellationToken ct = default);

    /// <summary>授予（或撤销）权限并持久化授权位；撤销后已加载插件立即停用。</summary>
    Task<PluginInfo> GrantPermissionsAsync(string pluginId, PluginPermissions permissions, CancellationToken ct = default);

    /// <summary>用户启用 / 禁用插件。</summary>
    Task<PluginInfo> SetEnabledAsync(string pluginId, bool enabled, CancellationToken ct = default);

    /// <summary>记录一次运行时失败；累计达阈值自动禁用（<c>PLG-2002</c>）。</summary>
    void ReportFailure(string pluginId);
}
