namespace NetLens.Modules.Plugins;

using NetLens.Kernel.Contracts;

/// <summary>
/// 插件扩展点注册表（§14.2）：登记项按 LIFO 回滚；回滚单项失败仅回调错误（记 <c>PLG-1003</c>）并继续，
/// 不阻塞卸载。
/// </summary>
public sealed class PluginRegistration : IPluginRegistration
{
    private readonly object _sync = new();
    private readonly List<(PluginExtension Extension, Action? Undo)> _entries = [];
    private readonly Action<string>? _onError;

    /// <summary>创建注册表。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="onError">单项回滚失败时的错误回调（宿主用于记 <c>PLG-1003</c>）。</param>
    public PluginRegistration(string pluginId, Action<string>? onError = null)
    {
        PluginId = pluginId ?? throw new ArgumentNullException(nameof(pluginId));
        _onError = onError;
    }

    /// <summary>插件标识。</summary>
    public string PluginId { get; }

    /// <inheritdoc />
    public IReadOnlyList<PluginExtension> Extensions
    {
        get
        {
            lock (_sync)
            {
                return [.. _entries.Select(e => e.Extension)];
            }
        }
    }

    /// <summary>已登记数量。</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    /// <inheritdoc />
    public void Add(string extensionPoint, string key, Action? onRollback = null)
    {
        if (string.IsNullOrWhiteSpace(extensionPoint))
        {
            throw new ArgumentException("扩展点名称不能为空。", nameof(extensionPoint));
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("扩展点键不能为空。", nameof(key));
        }

        lock (_sync)
        {
            _entries.Add((new PluginExtension(PluginId, extensionPoint.Trim(), key.Trim()), onRollback));
        }
    }

    /// <summary>按 LIFO 回滚全部登记项，返回回滚数量（单项失败只回调错误不抛出）。</summary>
    public int Rollback()
    {
        List<(PluginExtension Extension, Action? Undo)> snapshot;
        lock (_sync)
        {
            snapshot = [.. _entries];
            _entries.Clear();
        }

        var rolled = 0;
        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            var (extension, undo) = snapshot[i];
            rolled++;
            if (undo is null)
            {
                continue;
            }

            try
            {
                undo();
            }
            catch (Exception ex)
            {
                _onError?.Invoke($"回滚扩展点 {extension.ExtensionPoint}/{extension.Key} 失败：{ex.Message}");
            }
        }

        return rolled;
    }
}
