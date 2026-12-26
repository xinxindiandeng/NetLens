namespace NetLens.Modules.Plugins;

using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// 可卸载插件加载上下文（§14.2）：<c>isCollectible=true</c>，优先从插件目录解析依赖；
/// 宿主共享契约（<c>NetLens.Kernel.*</c>）返回 <c>null</c> 回落到默认上下文，保证类型标识一致。
/// </summary>
public sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver? _resolver;

    /// <summary>创建插件加载上下文。</summary>
    /// <param name="pluginDirectory">插件目录（<c>plugins/&lt;id&gt;/</c>）。</param>
    /// <param name="entryAssemblyPath">入口程序集路径（用于依赖解析；缺省时仅按目录探测）。</param>
    public PluginLoadContext(string pluginDirectory, string? entryAssemblyPath = null)
        : base($"NetLens.Plugin:{Path.GetFileName(pluginDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))}", isCollectible: true)
    {
        PluginDirectory = pluginDirectory;
        _resolver = !string.IsNullOrEmpty(entryAssemblyPath) && File.Exists(entryAssemblyPath)
            ? new AssemblyDependencyResolver(entryAssemblyPath)
            : null;
    }

    /// <summary>插件目录。</summary>
    public string PluginDirectory { get; }

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (IsHostShared(assemblyName.Name))
        {
            return null;
        }

        var resolved = _resolver?.ResolveAssemblyToPath(assemblyName);
        if (resolved is not null && File.Exists(resolved))
        {
            return LoadFromAssemblyPath(resolved);
        }

        var candidate = Path.Combine(PluginDirectory, $"{assemblyName.Name}.dll");
        return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
    }

    private static bool IsHostShared(string? assemblyName) =>
        assemblyName is not null
        && (string.Equals(assemblyName, "NetLens.Kernel", StringComparison.OrdinalIgnoreCase)
            || assemblyName.StartsWith("NetLens.Kernel.", StringComparison.OrdinalIgnoreCase));
}
