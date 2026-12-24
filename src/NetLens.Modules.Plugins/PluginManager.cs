namespace NetLens.Modules.Plugins;

using NetLens.Kernel.Contracts;

/// <summary>
/// 插件管理器骨架：扫描插件目录、校验清单、按宿主版本判定兼容性。
/// <para>
/// 当前只到「发现」为止：不加载程序集（DotNet / ProcessIsolated 记为 <see cref="PluginState.Failed"/>），
/// 不注册任何声明式扩展点，也不做权限授权与配额（§14.2）。
/// </para>
/// </summary>
public sealed class PluginManager(string pluginsDirectory, Version? hostVersion = null, int maxPlugins = 32) : IPluginHost
{
    private readonly object _sync = new();
    private readonly PluginManifestLoader _loader = new();
    private readonly Version _hostVersion = hostVersion ?? new Version(3, 61, 0);
    private Dictionary<string, PluginInfo> _plugins = [];

    /// <summary>插件根目录（<c>plugins/</c>）。</summary>
    public string PluginsDirectory => pluginsDirectory;

    /// <inheritdoc />
    public IReadOnlyList<PluginInfo> List()
    {
        lock (_sync)
        {
            return [.. _plugins.Values.OrderBy(p => p.Id, StringComparer.Ordinal)];
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PluginInfo>> DiscoverAsync(CancellationToken ct = default)
    {
        var found = new Dictionary<string, PluginInfo>(StringComparer.Ordinal);
        if (Directory.Exists(pluginsDirectory))
        {
            var directories = Directory.GetDirectories(pluginsDirectory);
            Array.Sort(directories, StringComparer.Ordinal);
            foreach (var directory in directories)
            {
                ct.ThrowIfCancellationRequested();
                if (found.Count >= maxPlugins)
                {
                    break;
                }

                var manifestPath = Path.Combine(directory, "plugin.json");
                if (!File.Exists(manifestPath))
                {
                    continue;
                }

                var folder = Path.GetFileName(directory);
                var bytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
                var manifest = _loader.Parse(bytes, out var error);
                found[folder] = manifest is null
                    ? new PluginInfo(folder, folder, "0.0.0", PluginKind.Declarative, PluginState.Failed, [], FailureCount: 1, LastError: error)
                    : Evaluate(manifest);
            }
        }

        lock (_sync)
        {
            _plugins = found;
            return [.. _plugins.Values.OrderBy(p => p.Id, StringComparer.Ordinal)];
        }
    }

    private PluginInfo Evaluate(IPluginManifest manifest)
    {
        if (Version.TryParse(manifest.MinHostVersion, out var minHost) && minHost > _hostVersion)
        {
            return ToInfo(manifest, PluginState.Incompatible, $"PLG-2001 宿主版本 {_hostVersion} 低于插件要求 {minHost}");
        }

        return manifest.Kind switch
        {
            PluginKind.Declarative => ToInfo(manifest, PluginState.Discovered, null),
            _ => ToInfo(manifest, PluginState.Failed, $"PLG-2001 {manifest.Kind} 装载器未实现，仅完成清单校验"),
        };
    }

    private static PluginInfo ToInfo(IPluginManifest manifest, PluginState state, string? error) =>
        new(manifest.Id, manifest.Name, manifest.Version, manifest.Kind, state, manifest.Capabilities,
            FailureCount: state is PluginState.Failed ? 1 : 0, LastError: error);
}
