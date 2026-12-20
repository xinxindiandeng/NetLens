namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Capabilities;

/// <summary>模块元数据（显式声明，无反射扫描）。</summary>
public sealed record ModuleDescriptor(
    string Id,
    string DisplayName,
    string AssemblyName,
    bool Required,
    ModuleLoadTrigger LoadTrigger,
    int SizeBudgetKB = 0) : IModuleDescriptor
{
    /// <summary>依赖的模块 ID（默认空集合）。</summary>
    public IReadOnlyList<string> DependsOn { get; init; } = Array.Empty<string>();

    /// <summary>支持的宿主形态（默认空集合表示全部）。</summary>
    public IReadOnlyList<HostProfile> Hosts { get; init; } = Array.Empty<HostProfile>();
}
