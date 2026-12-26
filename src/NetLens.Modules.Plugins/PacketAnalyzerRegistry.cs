namespace NetLens.Modules.Plugins;

using NetLens.Kernel.Contracts;

/// <summary>
/// 插件分析器注册表（M15，实现 <see cref="IPacketAnalyzerRegistry"/>）：按 Order 升序维护分析器描述；
/// 登记时若注入 <see cref="PluginManager"/> 则要求插件已授予 <c>RegisterAnalyzer</c> 权限；
/// 重复 Id、超过上限（默认 64）或越权注销返回 <c>false</c>（线程安全）。
/// </summary>
public sealed class PacketAnalyzerRegistry : IPacketAnalyzerRegistry
{
    /// <summary>默认最多分析器数。</summary>
    public const int DefaultMaxAnalyzers = 64;

    private readonly object _sync = new();
    private readonly List<PacketAnalyzerDescriptor> _analyzers = [];
    private readonly PluginManager? _plugins;
    private readonly int _maxAnalyzers;

    /// <summary>构造分析器注册表。</summary>
    /// <param name="plugins">插件管理器（权限校验；为空时不校验权限，仅供宿主内置登记）。</param>
    /// <param name="maxAnalyzers">最多登记数（默认 64）。</param>
    public PacketAnalyzerRegistry(PluginManager? plugins = null, int maxAnalyzers = DefaultMaxAnalyzers)
    {
        if (maxAnalyzers <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAnalyzers), "分析器上限必须大于 0。");
        }

        _plugins = plugins;
        _maxAnalyzers = maxAnalyzers;
    }

    /// <inheritdoc />
    public IReadOnlyList<PacketAnalyzerDescriptor> Analyzers
    {
        get
        {
            lock (_sync)
            {
                return [.. _analyzers];
            }
        }
    }

    /// <inheritdoc />
    public event Action? Changed;

    /// <inheritdoc />
    public bool Register(PacketAnalyzerDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.Id) || string.IsNullOrWhiteSpace(descriptor.PluginId))
        {
            return false;
        }

        if (_plugins is not null && !_plugins.GrantedPermissions(descriptor.PluginId).RegisterAnalyzer)
        {
            return false;
        }

        lock (_sync)
        {
            if (_analyzers.Count >= _maxAnalyzers
                || _analyzers.Any(item => string.Equals(item.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            _analyzers.Add(descriptor);
            _analyzers.Sort(static (left, right) =>
            {
                var order = left.Order.CompareTo(right.Order);
                return order != 0 ? order : string.CompareOrdinal(left.Id, right.Id);
            });
        }

        Changed?.Invoke();
        return true;
    }

    /// <inheritdoc />
    public bool Unregister(string analyzerId, string pluginId)
    {
        lock (_sync)
        {
            var index = _analyzers.FindIndex(item =>
                string.Equals(item.Id, analyzerId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return false;
            }

            _analyzers.RemoveAt(index);
        }

        Changed?.Invoke();
        return true;
    }
}
