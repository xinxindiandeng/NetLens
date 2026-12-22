namespace NetLens.Kernel.Models;

/// <summary>代理服务器运行状态。</summary>
public enum ProxyState
{
    /// <summary>未启动。</summary>
    Stopped,

    /// <summary>正在监听并接受连接。</summary>
    Running,

    /// <summary>正在停止（监听已关闭，等待活动连接收尾）。</summary>
    Stopping,

    /// <summary>因监听/驱动失败进入故障态。</summary>
    Faulted,
}
