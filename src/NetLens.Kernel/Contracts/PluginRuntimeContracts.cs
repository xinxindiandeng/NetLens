namespace NetLens.Kernel.Contracts;

/// <summary>插件分析器描述（M15 分析器表，§14.3）。</summary>
/// <param name="Id">分析器标识（插件内唯一）。</param>
/// <param name="PluginId">所属插件标识。</param>
/// <param name="DisplayName">展示名。</param>
/// <param name="Order">执行顺序（升序）。</param>
public sealed record PacketAnalyzerDescriptor(string Id, string PluginId, string DisplayName, int Order = 100);

/// <summary>插件分析器注册表契约（M15）：登记 / 注销插件分析器；超时与异常隔离由调用方包检查服务负责。</summary>
public interface IPacketAnalyzerRegistry
{
    /// <summary>当前已登记分析器（按 Order 升序，其次 Id）。</summary>
    IReadOnlyList<PacketAnalyzerDescriptor> Analyzers { get; }

    /// <summary>登记分析器；重复 Id、超过上限或插件权限不足返回 <c>false</c>。</summary>
    /// <param name="descriptor">分析器描述。</param>
    bool Register(PacketAnalyzerDescriptor descriptor);

    /// <summary>按 Id 注销（仅所属插件可注销自己的分析器）。</summary>
    /// <param name="analyzerId">分析器标识。</param>
    /// <param name="pluginId">所属插件标识。</param>
    bool Unregister(string analyzerId, string pluginId);

    /// <summary>登记表变化通知。</summary>
    event Action? Changed;
}
