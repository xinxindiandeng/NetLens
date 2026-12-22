namespace NetLens.Kernel.Workspaces;

using NetLens.Kernel.Capabilities;

/// <summary>
/// 运行时能力快照（<see cref="RuntimeCapabilities"/> 为静态探测类，无法按实例传入；
/// 面板门控在组合根取一次快照后按快照解析）。<see cref="Features"/> 为宿主已接线的功能键（如 <c>breakpoint</c> / <c>webhook</c>），
/// <see cref="Modules"/> 为已加载模块 Id。
/// </summary>
/// <param name="Host">宿主形态。</param>
/// <param name="DynamicCodeSupported">是否支持动态代码生成。</param>
/// <param name="DynamicAssemblyLoading">是否支持动态程序集加载。</param>
/// <param name="DynamicPlugins">是否支持动态插件。</param>
/// <param name="RuntimeScripting">是否支持运行时脚本。</param>
/// <param name="InterpreterScripting">是否支持解释型脚本。</param>
/// <param name="CompiledFilters">是否支持编译型显示过滤器。</param>
/// <param name="Features">已接线功能键（不区分大小写）。</param>
/// <param name="Modules">已加载模块 Id（不区分大小写）。</param>
public sealed record WorkspaceCapabilitySnapshot(
    HostProfile Host,
    bool DynamicCodeSupported,
    bool DynamicAssemblyLoading,
    bool DynamicPlugins,
    bool RuntimeScripting,
    bool InterpreterScripting,
    bool CompiledFilters,
    IReadOnlySet<string> Features,
    IReadOnlySet<string> Modules)
{
    /// <summary>从 <see cref="RuntimeCapabilities"/> 抓取当前快照。</summary>
    /// <param name="features">宿主已接线功能键（可空）。</param>
    /// <param name="modules">已加载模块 Id（可空）。</param>
    public static WorkspaceCapabilitySnapshot Capture(IEnumerable<string>? features = null, IEnumerable<string>? modules = null) => new(
        RuntimeCapabilities.Current,
        RuntimeCapabilities.DynamicCodeSupported,
        RuntimeCapabilities.DynamicAssemblyLoading,
        RuntimeCapabilities.DynamicPlugins,
        RuntimeCapabilities.RuntimeScripting,
        RuntimeCapabilities.InterpreterScripting,
        RuntimeCapabilities.CompiledFilters,
        new HashSet<string>(features ?? [], StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(modules ?? [], StringComparer.OrdinalIgnoreCase));

    /// <summary>判断能力键是否满足：内置键映射到运行时探测位，其余查 <see cref="Features"/>。</summary>
    /// <param name="key">能力键。</param>
    public bool HasCapability(string key) => key switch
    {
        "dynamic-code" => DynamicCodeSupported,
        "dynamic-assembly" => DynamicAssemblyLoading,
        "plugins" => DynamicPlugins,
        "runtime-scripting" => RuntimeScripting,
        "interpreter-scripting" => InterpreterScripting,
        "compiled-filters" => CompiledFilters,
        "desktop" => Host == HostProfile.Desktop,
        "cli" => Host == HostProfile.Cli,
        _ => Features.Contains(key),
    };

    /// <summary>判断模块 Id 是否已加载。</summary>
    /// <param name="moduleId">模块 Id。</param>
    public bool HasModule(string moduleId) => Modules.Contains(moduleId);
}
