namespace NetLens.Kernel.Models;

/// <summary>热插拔能力（主文档 §3.8.1）。</summary>
public enum HotSwapMode
{
    /// <summary>不可热插拔。</summary>
    None,

    /// <summary>数据/快照原子切换。</summary>
    DataSwap,

    /// <summary>可回收 ALC 模块（仅 JIT）。</summary>
    CollectibleModule,

    /// <summary>Worker/Helper 双版本并行。</summary>
    SideBySideProcess,

    /// <summary>插件重载。</summary>
    PluginReload,

    /// <summary>需重启。</summary>
    RestartRequired,
}
