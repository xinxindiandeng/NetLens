namespace NetLens.Kernel.Workspaces;

/// <summary>工作台面板注册表（UI 规范 §26.3）：显式注册、无反射，按 <see cref="WorkspacePanelDescriptor.Order"/> 排序。</summary>
public interface IWorkspacePanelRegistry
{
    /// <summary>全部已注册面板（按 Order 升序、同序按 Id）。</summary>
    IReadOnlyList<WorkspacePanelDescriptor> All { get; }

    /// <summary>按 Id 查找；未注册返回 <c>null</c>。</summary>
    /// <param name="id">面板 Id。</param>
    WorkspacePanelDescriptor? Find(string id);

    /// <summary>解析面板可用性（仅展示门控，不替代用例校验，W2）。</summary>
    /// <param name="id">面板 Id。</param>
    /// <param name="capabilities">运行时能力快照。</param>
    /// <param name="hasSelection">当前是否有选中的包 / 会话。</param>
    WorkspacePanelAvailability Resolve(string id, WorkspaceCapabilitySnapshot capabilities, bool hasSelection);
}

/// <summary>默认面板注册表：构造期显式登记，重复 Id 抛 <see cref="ArgumentException"/>。</summary>
public sealed class WorkspacePanelRegistry : IWorkspacePanelRegistry
{
    private readonly Dictionary<string, WorkspacePanelDescriptor> _panels = new(StringComparer.Ordinal);
    private IReadOnlyList<WorkspacePanelDescriptor> _ordered = [];

    /// <summary>构造空注册表。</summary>
    public WorkspacePanelRegistry()
    {
    }

    /// <summary>用显式清单构造注册表。</summary>
    /// <param name="panels">面板描述符集合。</param>
    public WorkspacePanelRegistry(IEnumerable<WorkspacePanelDescriptor> panels)
    {
        ArgumentNullException.ThrowIfNull(panels);
        foreach (var panel in panels)
        {
            Register(panel);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<WorkspacePanelDescriptor> All => _ordered;

    /// <summary>显式登记一个面板（W1：组合根调用，禁止反射扫描）。</summary>
    /// <param name="descriptor">面板描述符。</param>
    public void Register(WorkspacePanelDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.Id))
        {
            throw new ArgumentException("面板 Id 不能为空。", nameof(descriptor));
        }

        if (_panels.ContainsKey(descriptor.Id))
        {
            throw new ArgumentException($"面板 Id 重复：{descriptor.Id}", nameof(descriptor));
        }

        _panels.Add(descriptor.Id, descriptor);
        _ordered = [.. _panels.Values
            .OrderBy(panel => panel.Group)
            .ThenBy(panel => panel.Order)
            .ThenBy(panel => panel.Id, StringComparer.Ordinal)];
    }

    /// <inheritdoc />
    public WorkspacePanelDescriptor? Find(string id) =>
        string.IsNullOrEmpty(id) ? null : _panels.GetValueOrDefault(id);

    /// <inheritdoc />
    public WorkspacePanelAvailability Resolve(string id, WorkspaceCapabilitySnapshot capabilities, bool hasSelection)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        if (Find(id) is not { } panel)
        {
            return WorkspacePanelAvailability.Hidden;
        }

        if (panel.NeedsSelection && !hasSelection)
        {
            return WorkspacePanelAvailability.RequiresSelection;
        }

        if (!string.IsNullOrEmpty(panel.ModuleId) && !capabilities.HasModule(panel.ModuleId))
        {
            return WorkspacePanelAvailability.RequiresModule;
        }

        if (!string.IsNullOrEmpty(panel.RequiredCapability) && !capabilities.HasCapability(panel.RequiredCapability))
        {
            return WorkspacePanelAvailability.RequiresCapability;
        }

        return WorkspacePanelAvailability.Available;
    }
}
