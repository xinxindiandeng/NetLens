namespace NetLens.Kernel.Models;

/// <summary>更新应用模式（主文档 §3.8.1）。</summary>
public enum UpdateApplyMode
{
    /// <summary>覆盖安装（交由 Updater 事务替换，通常需重启）。</summary>
    Overwrite,

    /// <summary>局部更新（按组件增量，可待生效）。</summary>
    Partial,

    /// <summary>热插拔（运行中切换组件）。</summary>
    HotSwap,

    /// <summary>必须重启才能生效。</summary>
    RestartRequired,
}
