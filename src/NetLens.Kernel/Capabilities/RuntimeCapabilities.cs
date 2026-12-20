namespace NetLens.Kernel.Capabilities;

using System.Runtime.CompilerServices;

/// <summary>运行时能力探测：由运行时与宿主形态反推，业务层不得自行猜测“是不是 AOT”。</summary>
public static class RuntimeCapabilities
{
    /// <summary>是否支持动态代码生成（JIT）。</summary>
    public static bool DynamicCodeSupported => RuntimeFeature.IsDynamicCodeSupported;

    /// <summary>是否支持动态程序集加载（可回收 ALC 插件）。</summary>
    public static bool DynamicAssemblyLoading => DynamicCodeSupported;

    /// <summary>是否支持动态插件。</summary>
    public static bool DynamicPlugins => DynamicCodeSupported;

    /// <summary>是否支持运行时脚本。</summary>
    public static bool RuntimeScripting => DynamicCodeSupported;

    /// <summary>是否支持解释型脚本（AOT 友好）。</summary>
    public static bool InterpreterScripting => true;

    /// <summary>是否支持编译型显示过滤器（否则走解释执行）。</summary>
    public static bool CompiledFilters => DynamicCodeSupported;

    /// <summary>当前宿主形态（由组合根在进程入口设置一次）。</summary>
    public static HostProfile Current { get; set; } = HostProfile.Cli;
}
