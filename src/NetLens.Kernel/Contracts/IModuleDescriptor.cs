namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Capabilities;

/// <summary>模块元数据契约。</summary>
public interface IModuleDescriptor
{
    /// <summary>模块 ID（如 <c>capture</c>）。</summary>
    string Id { get; }

    /// <summary>显示名称。</summary>
    string DisplayName { get; }

    /// <summary>程序集名。</summary>
    string AssemblyName { get; }

    /// <summary>是否必选模块。</summary>
    bool Required { get; }

    /// <summary>加载时机。</summary>
    ModuleLoadTrigger LoadTrigger { get; }

    /// <summary>依赖的模块 ID。</summary>
    IReadOnlyList<string> DependsOn { get; }

    /// <summary>体积预算（KB）。</summary>
    int SizeBudgetKB { get; }

    /// <summary>支持的宿主形态。</summary>
    IReadOnlyList<HostProfile> Hosts { get; }
}
